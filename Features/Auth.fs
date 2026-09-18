namespace Backend

open System
open System.ComponentModel.DataAnnotations
open System.Net
open System.Net.Http
open System.Reflection
open System.Security.Claims
open System.Security.Cryptography
open System.Text.Json
open System.Text.Json.Serialization
open System.Threading.Tasks
open Microsoft.AspNetCore.Authentication.BearerToken
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Identity
open Microsoft.EntityFrameworkCore
open Microsoft.Extensions.Caching.Memory
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Logging
open Microsoft.Extensions.Options

module Auth =
    type private RegisterResult<'T> =
        HttpResults.Results<HttpResults.BadRequest<string>, HttpResults.ProblemHttpResult, HttpResults.Ok<'T>>

    type private ProblemOrOk<'T> = HttpResults.Results<HttpResults.ProblemHttpResult, HttpResults.Ok<'T>>

    type private ProblemOrSignIn = HttpResults.Results<HttpResults.ProblemHttpResult, HttpResults.SignInHttpResult>

    type private UnauthorizedOrSignIn =
        HttpResults.Results<HttpResults.UnauthorizedHttpResult, HttpResults.SignInHttpResult>

    module RoleNames =
        [<Literal>]
        let User = "User"

        [<Literal>]
        let Admin = "Admin"

    let toIdentityErrorDetail (result: IdentityResult) =
        result.Errors |> Seq.map (fun item -> item.Description) |> String.concat "; "

    [<CLIMutable>]
    type WechatLoginRequest =
        { [<Required>]
          Code: string }

    [<CLIMutable>]
    type RegisterRequest =
        { [<Required>]
          Username: string

          [<Required>]
          Password: string

          [<Required>]
          InviteCode: string }

    [<Literal>]
    let private MaxInviteCodeBatchCount = 100

    [<CLIMutable>]
    type GenerateInviteCodesRequest =
        { Count: string }

        member this.CountValue = Int32.Parse this.Count

        interface IValidatableObject with
            member this.Validate _ =
                seq {
                    if String.IsNullOrWhiteSpace this.Count then
                        yield ValidationResult("count is required", [ nameof this.Count ])
                    else
                        match Int32.TryParse this.Count with
                        | false, _ -> yield ValidationResult("count must be a valid integer", [ nameof this.Count ])
                        | true, value when value < 1 ->
                            yield ValidationResult("count must be at least 1", [ nameof this.Count ])
                        | true, value when value > MaxInviteCodeBatchCount ->
                            yield ValidationResult($"count must be <= {MaxInviteCodeBatchCount}", [ nameof this.Count ])
                        | _ -> ()
                }

        static member BindAsync(httpContext: HttpContext, _parameter: ParameterInfo) =
            ValueTask<GenerateInviteCodesRequest> { Count = httpContext.Request.Query["count"].ToString() }

    [<CLIMutable>]
    type RefreshTokenRequest =
        { RefreshToken: string }

        interface IValidatableObject with
            member this.Validate _ =
                seq {
                    if String.IsNullOrWhiteSpace this.RefreshToken then
                        yield ValidationResult("refreshToken is required", [ nameof this.RefreshToken ])
                }

    [<Literal>]
    let private DefaultWechatAccessTokenExpiresInSeconds = 7200

    [<Literal>]
    let private WechatAccessTokenExpiryBufferSeconds = 120

    let private wechatLoginProvider = "Wechat"
    let private inviteCodeChars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789".ToCharArray()

    let private generateInviteCodeRaw () =
        let bytes = Array.zeroCreate<byte> 12
        RandomNumberGenerator.Fill bytes

        bytes
        |> Array.map (fun value -> inviteCodeChars[int value % inviteCodeChars.Length])
        |> String

    let private generateUniqueInviteCodes (db: AppDbContext) (count: int) =
        let rec tryGenerateOne (reserved: Set<string>) attempt =
            task {
                let code = generateInviteCodeRaw ()

                if reserved.Contains code then
                    if attempt >= 12 then
                        return Error "failed to generate invite code"
                    else
                        return! tryGenerateOne reserved (attempt + 1)
                else
                    let! exists = db.InviteCodes.AnyAsync(fun item -> item.Code = code)

                    if exists then
                        if attempt >= 12 then
                            return Error "failed to generate invite code"
                        else
                            return! tryGenerateOne reserved (attempt + 1)
                    else
                        return Ok code
            }

        let rec loop (reserved: Set<string>) (acc: string list) (accCount: int) =
            task {
                if accCount >= count then
                    return Ok(acc |> List.rev |> List.toArray)
                else
                    let! result = tryGenerateOne reserved 0

                    match result with
                    | Error message -> return Error message
                    | Ok code -> return! loop (reserved.Add code) (code :: acc) (accCount + 1)
            }

        loop Set.empty [] 0

    let private bearerSignInResult (signInManager: SignInManager<AppUser>) (user: AppUser) =
        task {
            let! principal = signInManager.CreateUserPrincipalAsync user
            return TypedResults.SignIn(principal, authenticationScheme = IdentityConstants.BearerScheme)
        }

    type private WechatAccessTokenResponse() =
        member val access_token = "" with get, set
        member val expires_in = Nullable<int>() with get, set
        member val errcode = Nullable<int>() with get, set
        member val errmsg = "" with get, set

    type private WechatAccessToken =
        { Token: string; ExpiresInSeconds: int }

    [<AllowNullLiteral>]
    type private WechatPhoneInfoResponse() =
        member val phoneNumber = "" with get, set
        member val purePhoneNumber = "" with get, set

    type private WechatGetPhoneNumberResponse() =
        member val errcode = Nullable<int>() with get, set
        member val errmsg = "" with get, set
        member val phone_info: WechatPhoneInfoResponse = null with get, set

    type private WechatUserBootstrapStep =
        { Run: AppUser -> Task<IdentityResult>
          FailureTitle: string
          FailureLogTemplate: string }

    let private toWechatErrorMessage (errMsg: string) =
        if String.IsNullOrWhiteSpace errMsg then
            "wechat api error"
        else
            errMsg

    let private wechatJsonOptions =
        let options = JsonSerializerOptions(PropertyNameCaseInsensitive = true)
        options.NumberHandling <- JsonNumberHandling.AllowReadingFromString
        options

    let private deserializeWechatResponse<'T> (content: string) =
        if String.IsNullOrWhiteSpace content then
            Error "wechat response is empty"
        else
            try
                let parsed = JsonSerializer.Deserialize<'T>(content, wechatJsonOptions)

                if box parsed |> isNull then
                    Error "wechat response is null"
                else
                    Ok parsed
            with _ ->
                let preview =
                    if content.Length > 256 then
                        content.Substring(0, 256) + "..."
                    else
                        content

                Error $"invalid wechat response: {preview}"

    let private toWechatResponsePreview (content: string) =
        if String.IsNullOrWhiteSpace content then
            "<empty>"
        elif content.Length > 256 then
            content.Substring(0, 256) + "..."
        else
            content

    let private tryGetJsonPropertyCaseInsensitive (element: JsonElement) (propertyName: string) =
        if element.ValueKind <> JsonValueKind.Object then
            None
        else
            element.EnumerateObject()
            |> Seq.tryFind (fun item -> String.Equals(item.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            |> Option.map (fun item -> item.Value)

    let private tryGetJsonStringPropertyCaseInsensitive (element: JsonElement) (propertyName: string) =
        match tryGetJsonPropertyCaseInsensitive element propertyName with
        | None -> None
        | Some value ->
            match value.ValueKind with
            | JsonValueKind.String ->
                let result = value.GetString()

                if String.IsNullOrWhiteSpace result then
                    None
                else
                    Some result
            | JsonValueKind.Number
            | JsonValueKind.True
            | JsonValueKind.False -> Some(value.ToString())
            | _ -> None

    let private tryGetJsonIntPropertyCaseInsensitive (element: JsonElement) (propertyName: string) =
        match tryGetJsonPropertyCaseInsensitive element propertyName with
        | None -> None
        | Some value ->
            match value.ValueKind with
            | JsonValueKind.Number ->
                let mutable parsed = 0

                if value.TryGetInt32(&parsed) then Some parsed else None
            | JsonValueKind.String ->
                let text = value.GetString()
                let mutable parsed = 0

                if not (String.IsNullOrWhiteSpace text) && Int32.TryParse(text, &parsed) then
                    Some parsed
                else
                    None
            | _ -> None

    let private tryGetWechatPhoneNumber (phoneInfo: WechatPhoneInfoResponse) =
        if not (String.IsNullOrWhiteSpace phoneInfo.purePhoneNumber) then
            Some phoneInfo.purePhoneNumber
        // elif not (String.IsNullOrWhiteSpace phoneInfo.phoneNumber) then
        //     Some phoneInfo.phoneNumber
        else
            None

    let private parseWechatOpenId (content: string) =
        if String.IsNullOrWhiteSpace content then
            Error "wechat response is empty"
        else
            try
                use document = JsonDocument.Parse content
                let root = document.RootElement

                match tryGetJsonStringPropertyCaseInsensitive root "openid" with
                | Some openId -> Ok openId
                | None ->
                    match tryGetJsonIntPropertyCaseInsensitive root "errcode" with
                    | Some errCode when errCode <> 0 ->
                        let errMsg =
                            tryGetJsonStringPropertyCaseInsensitive root "errmsg" |> Option.defaultValue ""

                        Error(toWechatErrorMessage errMsg)
                    | _ ->
                        let preview = toWechatResponsePreview content
                        Error $"unable to parse wechat openid response: {preview}"
            with _ ->
                let preview = toWechatResponsePreview content
                Error $"invalid wechat response: {preview}"

    let private parseWechatAccessToken (content: string) =
        deserializeWechatResponse<WechatAccessTokenResponse> content
        |> Result.bind (fun response ->
            let token = response.access_token

            if not (String.IsNullOrWhiteSpace token) then
                let expiresInSeconds =
                    if response.expires_in.HasValue && response.expires_in.Value > 0 then
                        response.expires_in.Value
                    else
                        DefaultWechatAccessTokenExpiresInSeconds

                Ok
                    { Token = token
                      ExpiresInSeconds = expiresInSeconds }
            elif not (isNull token) then
                Error "wechat access token is empty"
            elif response.errcode.HasValue then
                Error(toWechatErrorMessage response.errmsg)
            else
                Error "unable to parse wechat access token response")

    let private resolveWechatAccessTokenCacheSeconds (expiresInSeconds: int) =
        let cacheSeconds = expiresInSeconds - WechatAccessTokenExpiryBufferSeconds
        max 60 cacheSeconds

    let private parseWechatPurePhoneNumber (content: string) =
        deserializeWechatResponse<WechatGetPhoneNumberResponse> content
        |> Result.bind (fun response ->
            if response.errcode.HasValue && response.errcode.Value <> 0 then
                Error(toWechatErrorMessage response.errmsg)
            else if isNull response.phone_info then
                Error "unable to parse wechat phone response"
            else
                match tryGetWechatPhoneNumber response.phone_info with
                | Some phoneNumber -> Ok phoneNumber
                | None -> Error "wechat phone number is missing")

    let private sendWechatRequest
        (logger: ILogger)
        (operationName: string)
        (requestFailureMessage: string)
        (send: unit -> Task<HttpResponseMessage>)
        =
        task {
            let! response = send ()
            use response = response
            let! content = response.Content.ReadAsStringAsync()

            if not response.IsSuccessStatusCode then
                logger.LogError(
                    "Wechat {Operation} failed with status {StatusCode}",
                    operationName,
                    int response.StatusCode
                )

                return Error $"{requestFailureMessage} ({int response.StatusCode})"
            else
                return Ok content
        }

    let private fetchWechatOpenId
        (httpClientFactory: IHttpClientFactory)
        (wechatOptions: AppOptions.WechatOptions)
        (logger: ILogger)
        (code: string)
        =
        task {
            let appId = WebUtility.UrlEncode wechatOptions.AppId
            let appSecret = WebUtility.UrlEncode wechatOptions.AppSecret
            let jsCode = WebUtility.UrlEncode code

            let requestUrl =
                $"https://api.weixin.qq.com/sns/jscode2session?appid={appId}&secret={appSecret}&js_code={jsCode}&grant_type=authorization_code"

            try
                let client = httpClientFactory.CreateClient "wechat-auth"

                let! responseResult =
                    sendWechatRequest logger "jscode2session" "wechat api request failed" (fun () ->
                        client.GetAsync requestUrl)

                match responseResult with
                | Error message -> return Error message
                | Ok content -> return parseWechatOpenId content
            with ex ->
                logger.LogError(ex, "Wechat jscode2session call failed")
                return Error "failed to request wechat api"
        }

    let private fetchWechatPurePhone
        (httpClientFactory: IHttpClientFactory)
        (memoryCache: IMemoryCache)
        (wechatOptions: AppOptions.WechatOptions)
        (logger: ILogger)
        (code: string)
        =
        task {
            let appId = WebUtility.UrlEncode wechatOptions.AppId
            let appSecret = WebUtility.UrlEncode wechatOptions.AppSecret

            let requestTokenUrl =
                $"https://api.weixin.qq.com/cgi-bin/token?grant_type=client_credential&appid={appId}&secret={appSecret}"

            let accessTokenCacheKey = $"wechat:access-token:{wechatOptions.AppId}"

            try
                let client = httpClientFactory.CreateClient "wechat-auth"
                let mutable cachedAccessToken = Unchecked.defaultof<string>

                let! accessTokenResult =
                    task {
                        if
                            memoryCache.TryGetValue(accessTokenCacheKey, &cachedAccessToken)
                            && not (String.IsNullOrWhiteSpace cachedAccessToken)
                        then
                            return Ok cachedAccessToken
                        else
                            let! tokenResult =
                                sendWechatRequest logger "access token request" "wechat token request failed" (fun () ->
                                    client.GetAsync requestTokenUrl)

                            match tokenResult with
                            | Error message -> return Error message
                            | Ok tokenContent ->
                                match parseWechatAccessToken tokenContent with
                                | Error message -> return Error message
                                | Ok tokenInfo ->
                                    let cacheSeconds = resolveWechatAccessTokenCacheSeconds tokenInfo.ExpiresInSeconds

                                    let cacheOptions = MemoryCacheEntryOptions()

                                    cacheOptions.AbsoluteExpirationRelativeToNow <-
                                        TimeSpan.FromSeconds(float cacheSeconds)

                                    memoryCache.Set(accessTokenCacheKey, tokenInfo.Token, cacheOptions) |> ignore
                                    return Ok tokenInfo.Token
                    }

                match accessTokenResult with
                | Error message -> return Error message
                | Ok accessToken ->
                    let encodedAccessToken = WebUtility.UrlEncode accessToken

                    let requestPhoneUrl =
                        $"https://api.weixin.qq.com/wxa/business/getuserphonenumber?access_token={encodedAccessToken}"

                    let payload = JsonSerializer.Serialize {| code = code |}

                    use requestContent =
                        new StringContent(payload, Text.Encoding.UTF8, "application/json")

                    let! phoneResult =
                        sendWechatRequest logger "getuserphonenumber" "wechat phone request failed" (fun () ->
                            client.PostAsync(requestPhoneUrl, requestContent))

                    match phoneResult with
                    | Error message -> return Error message
                    | Ok phoneContent -> return parseWechatPurePhoneNumber phoneContent
            with ex ->
                logger.LogError(ex, "Wechat getuserphonenumber call failed")
                return Error "failed to request wechat api"
        }

    let private createWechatUser
        (userManager: UserManager<AppUser>)
        (db: AppDbContext)
        (logger: ILogger)
        (metrics: Observability.BusinessMetrics)
        (user: AppUser)
        (extraStep: WechatUserBootstrapStep option)
        =
        task {
            let! createResult = userManager.CreateAsync user

            if not createResult.Succeeded then
                let details = toIdentityErrorDetail createResult
                metrics.AuthLogin(Observability.MetricResult.Failed, Observability.AuthProvider.Wechat)
                logger.LogError("Wechat login user create failed: {Reason}", details)

                return
                    Error(
                        TypedResults.Problem(
                            statusCode = StatusCodes.Status500InternalServerError,
                            title = "failed to create user"
                        )
                    )
            else
                let! addUserRoleResult = userManager.AddToRoleAsync(user, RoleNames.User)

                if not addUserRoleResult.Succeeded then
                    let detail = toIdentityErrorDetail addUserRoleResult
                    let! _ = userManager.DeleteAsync user
                    metrics.AuthLogin(Observability.MetricResult.Failed, Observability.AuthProvider.Wechat)

                    logger.LogError("Wechat login assign default role failed: {Reason}", detail)

                    return
                        Error(
                            TypedResults.Problem(
                                statusCode = StatusCodes.Status500InternalServerError,
                                title = "failed to assign default role"
                            )
                        )
                else
                    let! stepFailure =
                        match extraStep with
                        | None -> Task.FromResult None
                        | Some step ->
                            task {
                                let! stepResult = step.Run user

                                if stepResult.Succeeded then
                                    return None
                                else
                                    let detail = toIdentityErrorDetail stepResult
                                    let! _ = userManager.DeleteAsync user

                                    metrics.AuthLogin(
                                        Observability.MetricResult.Failed,
                                        Observability.AuthProvider.Wechat
                                    )

                                    logger.LogError(step.FailureLogTemplate, detail)

                                    return
                                        Some(
                                            TypedResults.Problem(
                                                statusCode = StatusCodes.Status500InternalServerError,
                                                title = step.FailureTitle
                                            )
                                        )
                            }

                    if stepFailure.IsSome then
                        return Error stepFailure.Value
                    else
                        let now = DateTimeOffset.UtcNow

                        let profile =
                            UserProfileEntity(UserId = user.Id, Name = user.UserName, CreatedAt = now, UpdatedAt = now)

                        db.UserProfiles.Add profile |> ignore
                        let! _ = db.SaveChangesAsync()
                        metrics.AuthLogin(Observability.MetricResult.Success, Observability.AuthProvider.Wechat)

                        return Ok user
        }

    let map (app: WebApplication) =
        let auth =
            app.MapGroup "/auth" |> EndpointValidation.enableDataAnnotationsValidation

        let logger = app.Logger
        let metrics = app.Services.GetRequiredService<Observability.BusinessMetrics>()

        auth.MapPost(
            "/register",
            Func<RegisterRequest, UserManager<AppUser>, AppDbContext, Task<RegisterResult<_>>>
                (fun request userManager db ->
                    task {
                        let! invite = db.InviteCodes.SingleOrDefaultAsync(fun item -> item.Code = request.InviteCode)

                        if isNull invite then
                            metrics.AuthRegister Observability.MetricResult.Failed
                            logger.LogError "Register failed: invalid invite code"
                            return RegisterResult<_>.op_Implicit (TypedResults.BadRequest "invite code is invalid")
                        elif invite.UsedByUserId.HasValue then
                            metrics.AuthRegister Observability.MetricResult.Failed

                            let! user =
                                db.Users
                                    .AsNoTracking()
                                    .SingleOrDefaultAsync(fun item -> item.Id = invite.UsedByUserId.Value)

                            let usedBy =
                                if isNull user || String.IsNullOrWhiteSpace user.UserName then
                                    failwith "user not found for used invite code"
                                else
                                    user.UserName

                            logger.LogError("Register failed: invite code already used by {UsedBy}", usedBy)

                            return
                                RegisterResult<_>
                                    .op_Implicit (
                                        TypedResults.Problem(
                                            statusCode = StatusCodes.Status409Conflict,
                                            title = $"invite code already used by {usedBy}"
                                        )
                                    )
                        else
                            use! transaction = db.Database.BeginTransactionAsync()

                            try
                                let user = AppUser(UserName = request.Username)
                                let! createUserResult = userManager.CreateAsync(user, request.Password)

                                if not createUserResult.Succeeded then
                                    let detail = toIdentityErrorDetail createUserResult
                                    metrics.AuthRegister Observability.MetricResult.Failed
                                    logger.LogError("Register failed during user creation: {Reason}", detail)

                                    return
                                        RegisterResult<_>
                                            .op_Implicit (TypedResults.Problem(title = "failed to create user"))
                                else
                                    let! addAdminRoleResult = userManager.AddToRoleAsync(user, RoleNames.Admin)

                                    if not addAdminRoleResult.Succeeded then
                                        let detail = toIdentityErrorDetail addAdminRoleResult
                                        metrics.AuthRegister Observability.MetricResult.Failed

                                        logger.LogError(
                                            "Register failed when assigning admin role for user {UserId}: {Reason}",
                                            user.Id,
                                            detail
                                        )

                                        return
                                            RegisterResult<_>
                                                .op_Implicit (
                                                    TypedResults.Problem(title = "failed to assign admin role")
                                                )
                                    else
                                        let now = DateTimeOffset.UtcNow

                                        let profile =
                                            UserProfileEntity(
                                                UserId = user.Id,
                                                Name = user.UserName,
                                                CreatedAt = now,
                                                UpdatedAt = now
                                            )

                                        db.UserProfiles.Add profile |> ignore

                                        invite.UsedByUserId <- Nullable user.Id
                                        invite.UsedAt <- Nullable now

                                        let! _ = db.SaveChangesAsync()
                                        do! transaction.CommitAsync()
                                        metrics.AuthRegister Observability.MetricResult.Success

                                        return
                                            RegisterResult<_>
                                                .op_Implicit (
                                                    TypedResults.Ok
                                                        {| userId = user.Id
                                                           username = user.UserName
                                                           role = RoleNames.Admin |}

                                                )
                            with
                            | :? DbUpdateConcurrencyException ->
                                metrics.AuthRegister Observability.MetricResult.Failed
                                logger.LogError "Register failed because invite code has been consumed"

                                return
                                    RegisterResult<_>
                                        .op_Implicit (
                                            TypedResults.Problem(
                                                statusCode = StatusCodes.Status409Conflict,
                                                title = "invite code already used"
                                            )
                                        )
                            | ex when Db.isUniqueViolation ex ->
                                metrics.AuthRegister Observability.MetricResult.Failed
                                logger.LogError(ex, "Register failed due to concurrent invite-code usage")

                                return
                                    RegisterResult<_>
                                        .op_Implicit (
                                            TypedResults.Problem(
                                                statusCode = StatusCodes.Status409Conflict,
                                                title = "invite code already used"
                                            )
                                        )
                            | ex ->
                                metrics.AuthRegister Observability.MetricResult.Failed
                                logger.LogError(ex, "Register failed with unexpected error")

                                return
                                    RegisterResult<_>
                                        .op_Implicit (
                                            TypedResults.Problem(
                                                statusCode = StatusCodes.Status500InternalServerError,
                                                title = "failed to register user"
                                            )
                                        )
                    })
        )
        |> ignore

        auth
            .MapPost(
                "/invite-codes",
                Func<
                    ClaimsPrincipal,
                    GenerateInviteCodesRequest,
                    UserManager<AppUser>,
                    AppDbContext,
                    Task<ProblemOrOk<_>>
                 >
                    (fun principal request userManager db ->
                        task {
                            let userId = userManager.GetUserId principal |> Guid.Parse
                            let count = request.CountValue
                            let! codeResult = generateUniqueInviteCodes db count

                            match codeResult with
                            | Error message ->
                                logger.LogError("Generate invite code failed: {Reason}", message)

                                return
                                    ProblemOrOk<_>
                                        .op_Implicit (
                                            TypedResults.Problem(
                                                statusCode = StatusCodes.Status500InternalServerError,
                                                title = "failed to generate invite code"
                                            )
                                        )
                            | Ok codes ->
                                let invites =
                                    codes
                                    |> Array.map (fun code ->
                                        InviteCodeEntity(
                                            Code = code,
                                            CreatedByUserId = userId,
                                            CreatedAt = DateTimeOffset.UtcNow
                                        ))

                                db.InviteCodes.AddRange invites |> ignore

                                try
                                    let! _ = db.SaveChangesAsync()

                                    return
                                        ProblemOrOk<_>
                                            .op_Implicit (
                                                TypedResults.Ok
                                                    {| count = invites.Length
                                                       items =
                                                        invites
                                                        |> Array.map (fun invite ->
                                                            {| inviteId = invite.Id
                                                               code = invite.Code
                                                               createdAt = invite.CreatedAt |}) |}

                                            )
                                with ex when Db.isUniqueViolation ex ->
                                    logger.LogError(ex, "Generate invite code hit unique constraint")

                                    return
                                        ProblemOrOk<_>
                                            .op_Implicit (
                                                TypedResults.Problem(
                                                    statusCode = StatusCodes.Status409Conflict,
                                                    title = "failed to generate unique invite code, please retry"
                                                )
                                            )
                        })
            )
            .RequireAuthorization
            "AdminOnly"
        |> ignore

        auth.MapPost(
            "/wechat-login",
            Func<
                WechatLoginRequest,
                UserManager<AppUser>,
                SignInManager<AppUser>,
                AppDbContext,
                IOptions<AppOptions.WechatOptions>,
                IHttpClientFactory,
                Task<ProblemOrSignIn>
             >
                (fun request userManager signInManager db wechatOptionsAccessor httpClientFactory ->
                    task {
                        let code = request.Code
                        let wechatOptions = wechatOptionsAccessor.Value
                        let! openIdResult = fetchWechatOpenId httpClientFactory wechatOptions logger code

                        match openIdResult with
                        | Error message ->
                            metrics.AuthLogin(Observability.MetricResult.Failed, Observability.AuthProvider.Wechat)
                            logger.LogError("Wechat login failed: {Reason}", message)

                            return
                                ProblemOrSignIn.op_Implicit (
                                    TypedResults.Problem(
                                        statusCode = StatusCodes.Status502BadGateway,
                                        title = "Wechat login failed"
                                    )
                                )
                        | Ok openId ->
                            if String.IsNullOrWhiteSpace openId then
                                metrics.AuthLogin(Observability.MetricResult.Failed, Observability.AuthProvider.Wechat)
                                logger.LogError "Wechat login failed: empty openid from provider"

                                return
                                    ProblemOrSignIn.op_Implicit (
                                        TypedResults.Problem(
                                            statusCode = StatusCodes.Status502BadGateway,
                                            title = "wechat openid is empty"
                                        )
                                    )
                            else
                                let! foundByLogin = userManager.FindByLoginAsync(wechatLoginProvider, openId)

                                if not (isNull foundByLogin) then
                                    metrics.AuthLogin(
                                        Observability.MetricResult.Success,
                                        Observability.AuthProvider.Wechat
                                    )

                                    let! signInResult = bearerSignInResult signInManager foundByLogin
                                    return ProblemOrSignIn.op_Implicit signInResult
                                else
                                    let bootstrapStep =
                                        { Run =
                                            fun user ->
                                                userManager.AddLoginAsync(
                                                    user,
                                                    UserLoginInfo(wechatLoginProvider, openId, null)
                                                )
                                          FailureTitle = "failed to bind wechat login to user"
                                          FailureLogTemplate = "Wechat login add UserLogins failed: {Reason}" }

                                    let user = AppUser(UserName = $"WX{Guid.NewGuid():N}")

                                    let! createResult =
                                        createWechatUser userManager db logger metrics user (Some bootstrapStep)

                                    match createResult with
                                    | Error result -> return ProblemOrSignIn.op_Implicit result
                                    | Ok createdUser ->
                                        let! signInResult = bearerSignInResult signInManager createdUser
                                        return ProblemOrSignIn.op_Implicit signInResult

                    })
        )
        |> ignore

        auth.MapPost(
            "/wechat-phone-login",
            Func<
                WechatLoginRequest,
                UserManager<AppUser>,
                SignInManager<AppUser>,
                AppDbContext,
                IOptions<AppOptions.WechatOptions>,
                IHttpClientFactory,
                IMemoryCache,
                Task<ProblemOrSignIn>
             >
                (fun request userManager signInManager db wechatOptionsAccessor httpClientFactory memoryCache ->
                    task {
                        let code = request.Code
                        let wechatOptions = wechatOptionsAccessor.Value
                        let! phoneResult = fetchWechatPurePhone httpClientFactory memoryCache wechatOptions logger code

                        match phoneResult with
                        | Error message ->
                            metrics.AuthLogin(Observability.MetricResult.Failed, Observability.AuthProvider.Wechat)
                            logger.LogError("Get wechat phone number failed: {Reason}", message)

                            return
                                ProblemOrSignIn.op_Implicit (
                                    TypedResults.Problem(
                                        statusCode = StatusCodes.Status502BadGateway,
                                        title = "Get wechat phone number failed"
                                    )
                                )
                        | Ok phoneNumber ->
                            if String.IsNullOrWhiteSpace phoneNumber then
                                metrics.AuthLogin(Observability.MetricResult.Failed, Observability.AuthProvider.Wechat)
                                logger.LogError "Wechat login failed: empty phone number from provider"

                                return
                                    ProblemOrSignIn.op_Implicit (
                                        TypedResults.Problem(
                                            statusCode = StatusCodes.Status502BadGateway,
                                            title = "wechat phone number is empty"
                                        )
                                    )
                            else
                                let! user = userManager.FindByNameAsync phoneNumber

                                if not (isNull user) then
                                    metrics.AuthLogin(
                                        Observability.MetricResult.Success,
                                        Observability.AuthProvider.Wechat
                                    )

                                    let! signInResult = bearerSignInResult signInManager user
                                    return ProblemOrSignIn.op_Implicit signInResult
                                else
                                    let user = AppUser(UserName = phoneNumber, PhoneNumber = phoneNumber)

                                    let! createResult = createWechatUser userManager db logger metrics user None

                                    match createResult with
                                    | Error result -> return ProblemOrSignIn.op_Implicit result
                                    | Ok createdUser ->
                                        let! signInResult = bearerSignInResult signInManager createdUser
                                        return ProblemOrSignIn.op_Implicit signInResult

                    })
        )
        |> ignore

        auth.MapPost(
            "/refresh",
            Func<
                RefreshTokenRequest,
                SignInManager<AppUser>,
                IOptionsMonitor<BearerTokenOptions>,
                Task<UnauthorizedOrSignIn>
             >
                (fun request signInManager bearerOptionsMonitor ->
                    task {
                        let bearerOptions = bearerOptionsMonitor.Get IdentityConstants.BearerScheme
                        let ticket = bearerOptions.RefreshTokenProtector.Unprotect request.RefreshToken

                        if isNull ticket || isNull ticket.Principal then
                            metrics.AuthRefresh Observability.MetricResult.Failed
                            return UnauthorizedOrSignIn.op_Implicit (TypedResults.Unauthorized())
                        elif
                            not ticket.Properties.ExpiresUtc.HasValue
                            || ticket.Properties.ExpiresUtc.Value <= DateTimeOffset.UtcNow
                        then
                            metrics.AuthRefresh Observability.MetricResult.Failed
                            return UnauthorizedOrSignIn.op_Implicit (TypedResults.Unauthorized())
                        else
                            let! user = signInManager.ValidateSecurityStampAsync ticket.Principal

                            if isNull user then
                                metrics.AuthRefresh Observability.MetricResult.Failed
                                return UnauthorizedOrSignIn.op_Implicit (TypedResults.Unauthorized())
                            else
                                let! principal = signInManager.CreateUserPrincipalAsync user
                                metrics.AuthRefresh Observability.MetricResult.Success

                                return
                                    UnauthorizedOrSignIn.op_Implicit (
                                        TypedResults.SignIn(
                                            principal,
                                            authenticationScheme = IdentityConstants.BearerScheme
                                        )
                                    )
                    })
        )
        |> ignore
