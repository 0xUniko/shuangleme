namespace Backend

open System
open System.Collections.Generic
open System.ComponentModel.DataAnnotations
open System.Linq
open System.Reflection
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Mvc
open Microsoft.AspNetCore.Routing
open Microsoft.Extensions.DependencyInjection

module AppOptions =
    [<CLIMutable>]
    type AdminPortalOptions =
        { [<Required>]
          BasePath: string }

    [<CLIMutable>]
    type ConnectionStringsOptions =
        { [<Required>]
          Postgres: string }

    [<CLIMutable>]
    type ObservabilityOptions =
        { ServiceName: string
          OtlpEndpoint: string
          OtlpProtocol: string
          OtlpHeaders: string }

    [<CLIMutable>]
    type AdminAccountOptions =
        { [<Required>]
          Username: string

          [<Required>]
          Password: string }

    [<CLIMutable>]
    type LlmOptions =
        { [<Required>]
          ApiKey: string

          [<Required>]
          Model: string

          [<Required>]
          BaseUrl: string }

    [<CLIMutable>]
    type WechatOptions =
        { [<Required>]
          AppId: string

          [<Required>]
          AppSecret: string }

    [<CLIMutable>]
    type S3Options =
        { [<Required>]
          Endpoint: string

          [<Required>]
          PublicEndpoint: string

          [<Required>]
          Region: string

          [<Required>]
          Bucket: string

          [<Required>]
          AccessKey: string

          [<Required>]
          SecretKey: string

          [<Range(1, Int32.MaxValue)>]
          MaxImageSizeMb: int }

module Cursor =
    let encode (createdAt: DateTimeOffset) (id: Guid) =
        let raw = $"{createdAt.UtcDateTime.Ticks}|{id:N}"
        Convert.ToBase64String(Encoding.UTF8.GetBytes raw)

    let tryDecode (value: string) =
        if String.IsNullOrWhiteSpace value then
            None
        else
            try
                let raw = Encoding.UTF8.GetString(Convert.FromBase64String value)
                let parts = raw.Split('|', StringSplitOptions.RemoveEmptyEntries)

                if parts.Length <> 2 then
                    None
                else
                    match Int64.TryParse(parts[0]), Guid.TryParse(parts[1]) with
                    | (true, ticks), (true, id) ->
                        Some(DateTimeOffset(DateTime(ticks, DateTimeKind.Utc), TimeSpan.Zero), id)
                    | _ -> None
            with _ ->
                None

module ChinaTime =
    let private beijingTimeZone =
        try
            TimeZoneInfo.FindSystemTimeZoneById "China Standard Time"
        with _ ->
            TimeZoneInfo.FindSystemTimeZoneById "Asia/Shanghai"

    let toBeijing (utc: DateTimeOffset) =
        TimeZoneInfo.ConvertTime(utc, beijingTimeZone)

    let currentYear (now: DateTimeOffset) = (toBeijing now).Year

    let currentDate (now: DateTimeOffset) =
        DateOnly.FromDateTime((toBeijing now).Date)

    let currentDateRange (now: DateTimeOffset) =
        let localNow = toBeijing now

        let start =
            DateTimeOffset(localNow.Year, localNow.Month, localNow.Day, 0, 0, 0, localNow.Offset)

        let ending = start.AddDays 1.0
        start.ToUniversalTime(), ending.ToUniversalTime()

module TestTypes =
    [<Literal>]
    let Joy = "joy"

    [<Literal>]
    let Unpleasant = "unpleasant"

module CommunityTopics =
    [<Literal>]
    let MaxTopicLength = 80

module Pagination =
    [<CLIMutable>]
    type CursorQuery =
        { [<Range(1, 100)>]
          Limit: Nullable<int>
          Cursor: string }

        member this.ResolvedLimit = if this.Limit.HasValue then this.Limit.Value else 20

        member this.ResolvedCursor =
            if String.IsNullOrWhiteSpace this.Cursor then
                None
            else
                Cursor.tryDecode this.Cursor

        interface IValidatableObject with
            member this.Validate _ =
                if
                    String.IsNullOrWhiteSpace this.Cursor
                    || Cursor.tryDecode this.Cursor |> Option.isSome
                then
                    Seq.empty
                else
                    seq { ValidationResult("Cursor must be a valid pagination cursor.", [ nameof this.Cursor ]) }

        static member BindAsync(httpContext: HttpContext, _parameter: ParameterInfo) =
            let query = httpContext.Request.Query
            let rawLimit = query["limit"].ToString()

            let limit =
                if String.IsNullOrWhiteSpace rawLimit then
                    Nullable()
                else
                    match Int32.TryParse rawLimit with
                    | true, value -> Nullable value
                    | _ -> raise (BadHttpRequestException "Query parameter 'limit' must be a valid integer.")

            let cursor = query["cursor"].ToString()

            ValueTask<CursorQuery> { Limit = limit; Cursor = cursor }

    let paginate (limit: int) (rows: IReadOnlyList<'T>) =
        let hasMore = rows.Count > limit

        let pageItems =
            if hasMore then
                rows |> Seq.take limit |> Seq.toArray
            else
                rows |> Seq.toArray

        hasMore, pageItems

    let buildNextCursor (hasMore: bool) (items: 'T array) (createdAt: 'T -> DateTimeOffset) (id: 'T -> Guid) =
        if hasMore && items.Length > 0 then
            let last = items[items.Length - 1]
            Cursor.encode (createdAt last) (id last)
        else
            null

    let applyCursorFilter
        (query: IQueryable<'T>)
        (cursor: (DateTimeOffset * Guid) option)
        (createdAt: 'T -> DateTimeOffset)
        (id: 'T -> Guid)
        =
        match cursor with
        | None -> query
        | Some(cursorAt, cursorId) ->
            query.Where(fun item ->
                createdAt item < cursorAt
                || createdAt item = cursorAt && (id item).CompareTo cursorId < 0)

module EndpointValidation =
    type private ValidationTarget =
        { ArgumentIndex: int
          ParameterName: string
          ParameterValidationAttributes: ValidationAttribute array
          ValidateObject: bool }

    let private hasParameterValidationMetadata (parameter: ParameterInfo) =
        parameter.GetCustomAttributes(typeof<ValidationAttribute>, true).Length > 0

    let private hasTypeValidationMetadata (parameterType: Type) =
        typeof<IValidatableObject>.IsAssignableFrom parameterType
        || parameterType.GetCustomAttributes(typeof<ValidationAttribute>, true).Length > 0
        || parameterType.GetProperties(BindingFlags.Public ||| BindingFlags.Instance)
           |> Array.exists (fun propertyInfo ->
               propertyInfo.GetCustomAttributes(typeof<ValidationAttribute>, true).Length > 0)

    let private shouldSkipParameterType (parameterType: Type) =
        parameterType = typeof<HttpContext>
        || parameterType = typeof<HttpRequest>
        || parameterType = typeof<HttpResponse>
        || parameterType = typeof<RequestDelegate>
        || parameterType = typeof<CancellationToken>
        || parameterType = typeof<System.Security.Claims.ClaimsPrincipal>
        || typeof<IFormFile>.IsAssignableFrom parameterType
        || typeof<IFormCollection>.IsAssignableFrom parameterType

    let private hasServiceBindingAttribute (parameter: ParameterInfo) =
        parameter.IsDefined(typeof<FromServicesAttribute>, true)
        || parameter.IsDefined(typeof<FromKeyedServicesAttribute>, true)

    let private resolveValidationTargets
        (methodInfo: MethodInfo)
        (isServiceParameter: Type -> bool)
        : ValidationTarget array =
        methodInfo.GetParameters()
        |> Array.mapi (fun index parameter -> index, parameter)
        |> Array.choose (fun (index, parameter) ->
            let parameterType = parameter.ParameterType
            let hasParameterMetadata = hasParameterValidationMetadata parameter
            let hasTypeMetadata = hasTypeValidationMetadata parameterType
            let hasValidationMetadata = hasParameterMetadata || hasTypeMetadata

            if not hasValidationMetadata then
                None
            elif shouldSkipParameterType parameterType then
                None
            elif hasServiceBindingAttribute parameter then
                None
            elif isServiceParameter parameterType then
                None
            else
                let parameterName =
                    if String.IsNullOrWhiteSpace parameter.Name then
                        $"arg{index}"
                    else
                        parameter.Name

                let parameterValidationAttributes =
                    parameter.GetCustomAttributes(typeof<ValidationAttribute>, true)
                    |> Seq.cast<ValidationAttribute>
                    |> Seq.toArray

                Some
                    { ArgumentIndex = index
                      ParameterName = parameterName
                      ParameterValidationAttributes = parameterValidationAttributes
                      ValidateObject = hasTypeMetadata })

    let private addValidationError
        (errors: Dictionary<string, ResizeArray<string>>)
        (memberName: string)
        (errorMessage: string)
        =
        let normalizedMemberName =
            if String.IsNullOrWhiteSpace memberName then
                ""
            else
                memberName

        let normalizedErrorMessage =
            if String.IsNullOrWhiteSpace errorMessage then
                "The input was invalid."
            else
                errorMessage

        let mutable existing = Unchecked.defaultof<ResizeArray<string>>

        if errors.TryGetValue(normalizedMemberName, &existing) then
            existing.Add normalizedErrorMessage
        else
            errors[normalizedMemberName] <- ResizeArray<string>([ normalizedErrorMessage ])

    let private toValidationProblemErrors (errors: Dictionary<string, ResizeArray<string>>) =
        let output = Dictionary<string, string[]>()

        for entry in errors do
            output[entry.Key] <- entry.Value |> Seq.distinct |> Seq.toArray

        output

    let enableDataAnnotationsValidation (group: RouteGroupBuilder) =
        group.AddEndpointFilterFactory(
            Func<EndpointFilterFactoryContext, EndpointFilterDelegate, EndpointFilterDelegate>(fun context next ->
                let serviceChecker =
                    context.ApplicationServices.GetService<IServiceProviderIsService>()

                let isServiceParameter parameterType =
                    not (isNull serviceChecker) && serviceChecker.IsService parameterType

                let targets = resolveValidationTargets context.MethodInfo isServiceParameter

                EndpointFilterDelegate(fun invocationContext ->
                    ValueTask<obj>(
                        task {
                            if targets.Length = 0 then
                                return! next.Invoke(invocationContext).AsTask()
                            else
                                let errors =
                                    Dictionary<string, ResizeArray<string>> StringComparer.OrdinalIgnoreCase

                                for target in targets do
                                    let argument = invocationContext.Arguments[target.ArgumentIndex]

                                    for attribute in target.ParameterValidationAttributes do
                                        let validationContext =
                                            ValidationContext(
                                                invocationContext.HttpContext,
                                                invocationContext.HttpContext.RequestServices,
                                                null
                                            )

                                        validationContext.MemberName <- target.ParameterName

                                        let validationResult =
                                            attribute.GetValidationResult(argument, validationContext)

                                        if not (isNull validationResult) then
                                            addValidationError
                                                errors
                                                target.ParameterName
                                                validationResult.ErrorMessage

                                    if target.ValidateObject && not (isNull argument) then
                                        let validationContext =
                                            ValidationContext(
                                                argument,
                                                invocationContext.HttpContext.RequestServices,
                                                null
                                            )

                                        let validationResults = ResizeArray<ValidationResult>()

                                        if
                                            not (
                                                Validator.TryValidateObject(
                                                    argument,
                                                    validationContext,
                                                    validationResults,
                                                    true
                                                )
                                            )
                                        then
                                            for validationResult in validationResults do
                                                let memberNames = validationResult.MemberNames |> Seq.toArray

                                                if memberNames.Length = 0 then
                                                    addValidationError
                                                        errors
                                                        target.ParameterName
                                                        validationResult.ErrorMessage
                                                else
                                                    for memberName in memberNames do
                                                        let key =
                                                            if String.IsNullOrWhiteSpace memberName then
                                                                target.ParameterName
                                                            else
                                                                memberName

                                                        addValidationError errors key validationResult.ErrorMessage

                                if errors.Count > 0 then
                                    let problemErrors = toValidationProblemErrors errors
                                    return TypedResults.ValidationProblem problemErrors :> obj
                                else
                                    return! next.Invoke(invocationContext).AsTask()
                        }
                    )))
        )
