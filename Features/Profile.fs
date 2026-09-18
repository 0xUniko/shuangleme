namespace Backend

open System
open System.ComponentModel.DataAnnotations
open System.Linq
open System.Security.Claims
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Http.HttpResults
open Microsoft.AspNetCore.Identity
open Microsoft.EntityFrameworkCore
open Microsoft.Extensions.DependencyInjection

module Profile =
    [<CLIMutable>]
    type UpdateProfileRequest =
        { [<MaxLength(400)>]
          AvatarUrl: string

          [<MaxLength(100)>]
          Nickname: string

          [<MaxLength(30)>]
          Gender: string

          [<Range(1970, 2020)>]
          BirthYear: Nullable<int>

          [<MaxLength(10)>]
          Mbti: string

          [<MaxLength(30)>]
          Zodiac: string

          [<MaxLength(60)>]
          ChineseZodiac: string

          [<MaxLength(100)>]
          Profession: string

          [<MaxLength(120)>]
          Location: string }

        interface IValidatableObject with
            member this.Validate _ =
                seq {
                    if not (isNull this.Nickname) && String.IsNullOrWhiteSpace this.Nickname then
                        yield ValidationResult("nickname must not be empty", [ nameof this.Nickname ])
                }

    [<CLIMutable>]
    type UpsertAddressRequest =
        { [<Required>]
          [<MaxLength(80)>]
          Name: string

          [<Required>]
          [<MaxLength(30)>]
          Phone: string

          [<Required>]
          [<MaxLength(60)>]
          Province: string

          [<Required>]
          [<MaxLength(60)>]
          City: string

          [<Required>]
          [<MaxLength(60)>]
          District: string

          [<Required>]
          [<MaxLength(200)>]
          Detail: string

          [<Required>]
          IsDefault: Nullable<bool> }

    let private ensureProfile (db: AppDbContext) (user: AppUser) =
        task {
            let! found = db.UserProfiles.SingleOrDefaultAsync(fun item -> item.UserId = user.Id)

            if isNull found then
                let now = DateTimeOffset.UtcNow

                let created =
                    UserProfileEntity(
                        UserId = user.Id,
                        Name =
                            (if String.IsNullOrWhiteSpace user.UserName then
                                 "用户"
                             else
                                 user.UserName),
                        CreatedAt = now,
                        UpdatedAt = now
                    )

                db.UserProfiles.Add created |> ignore
                let! _ = db.SaveChangesAsync()
                return created
            else
                return found
        }

    let private toAddressPayload (item: AddressEntity) =
        {| id = item.Id
           name = item.Name
           phone = item.Phone
           province = item.Province
           city = item.City
           district = item.District
           detail = item.Detail
           isDefault = item.IsDefault |}

    let private toProfilePayload (user: AppUser) (profile: UserProfileEntity) =
        {| nickname = profile.Name
           avatarUrl = profile.AvatarUrl
           gender = profile.Gender
           birthYear = Db.toOption profile.BirthYear
           mbti = profile.Mbti
           zodiac = profile.Zodiac
           chineseZodiac = profile.ChineseZodiac
           profession = profile.Profession
           location = profile.Location
           phone = user.PhoneNumber |}

    let private setAddressDefaults (db: AppDbContext) (userId: Guid) (targetId: Guid) (isDefault: bool) =
        task {
            if isDefault then
                let! rows = db.Addresses.Where(fun item -> item.UserId = userId && item.Id <> targetId).ToListAsync()

                for row in rows do
                    row.IsDefault <- false
        }

    type private UnauthorizedOrOk<'T> = Results<UnauthorizedHttpResult, Ok<'T>>
    type private NotFoundOrOk<'T> = Results<NotFound, Ok<'T>>

    let map (app: WebApplication) =
        let me = app.MapGroup "/me" |> EndpointValidation.enableDataAnnotationsValidation
        let metrics = app.Services.GetRequiredService<Observability.BusinessMetrics>()
        me.RequireAuthorization() |> ignore

        me.MapGet(
            "/profile",
            Func<ClaimsPrincipal, AppDbContext, UserManager<AppUser>, Task<UnauthorizedOrOk<_>>>
                (fun principal db userManager ->
                    task {
                        let! user = userManager.GetUserAsync principal

                        if isNull user then
                            return UnauthorizedOrOk<_>.op_Implicit (TypedResults.Unauthorized())
                        else
                            let! profile = ensureProfile db user
                            let! _ = Analytics.recordActivity db user.Id
                            return UnauthorizedOrOk<_>.op_Implicit (TypedResults.Ok(toProfilePayload user profile))
                    })
        )
        |> ignore

        let updateProfileHandler =
            Func<UpdateProfileRequest, ClaimsPrincipal, AppDbContext, UserManager<AppUser>, Task<UnauthorizedOrOk<_>>>
                (fun request principal db userManager ->
                    task {
                        let! user = userManager.GetUserAsync principal

                        if isNull user then
                            return UnauthorizedOrOk<_>.op_Implicit (TypedResults.Unauthorized())
                        else
                            let! profile = ensureProfile db user

                            if not (isNull request.Nickname) then
                                profile.Name <- request.Nickname

                            if not (isNull request.AvatarUrl) then
                                profile.AvatarUrl <- request.AvatarUrl

                            if not (isNull request.Gender) then
                                profile.Gender <- request.Gender

                            if request.BirthYear.HasValue then
                                profile.BirthYear <- request.BirthYear

                            if not (isNull request.Mbti) then
                                profile.Mbti <- request.Mbti

                            if not (isNull request.Zodiac) then
                                profile.Zodiac <- request.Zodiac

                            if not (isNull request.ChineseZodiac) then
                                profile.ChineseZodiac <- request.ChineseZodiac

                            if not (isNull request.Profession) then
                                profile.Profession <- request.Profession

                            if not (isNull request.Location) then
                                profile.Location <- request.Location

                            profile.UpdatedAt <- DateTimeOffset.UtcNow
                            let! _ = db.SaveChangesAsync()
                            let! _ = Analytics.recordActivity db user.Id
                            metrics.RecordProfileAction Observability.ProfileAction.Update

                            return UnauthorizedOrOk<_>.op_Implicit (TypedResults.Ok(toProfilePayload user profile))
                    })

        me.MapPut("/profile", updateProfileHandler) |> ignore
        me.MapMethods("/profile", [| "PATCH" |], updateProfileHandler) |> ignore

        me.MapGet(
            "/addresses",
            Func<ClaimsPrincipal, AppDbContext, UserManager<AppUser>, Task<Ok<_>>>(fun principal db userManager ->
                task {
                    let userId = userManager.GetUserId principal |> Guid.Parse

                    let! rows =
                        db.Addresses
                            .AsNoTracking()
                            .Where(fun item -> item.UserId = userId)
                            .OrderByDescending(fun item -> item.IsDefault)
                            .ThenByDescending(fun item -> item.UpdatedAt)
                            .ToListAsync()

                    let! _ = Analytics.recordActivity db userId

                    return TypedResults.Ok {| items = rows |> Seq.map toAddressPayload |> Seq.toArray |}
                })
        )
        |> ignore

        me.MapPost(
            "/addresses",
            Func<UpsertAddressRequest, ClaimsPrincipal, AppDbContext, UserManager<AppUser>, Task<Created<_>>>
                (fun request principal db userManager ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse
                        let now = DateTimeOffset.UtcNow

                        let row =
                            AddressEntity(
                                UserId = userId,
                                Name = request.Name,
                                Phone = request.Phone,
                                Province = request.Province,
                                City = request.City,
                                District = request.District,
                                Detail = request.Detail,
                                IsDefault = request.IsDefault.Value,
                                CreatedAt = now,
                                UpdatedAt = now
                            )

                        db.Addresses.Add row |> ignore
                        do! setAddressDefaults db userId row.Id row.IsDefault
                        let! _ = db.SaveChangesAsync()
                        let! _ = Analytics.recordActivity db userId
                        return TypedResults.Created($"/me/addresses/{row.Id}", toAddressPayload row)
                    })
        )
        |> ignore

        me.MapPut(
            "/addresses/{id:guid}",
            Func<Guid, UpsertAddressRequest, ClaimsPrincipal, AppDbContext, UserManager<AppUser>, Task<NotFoundOrOk<_>>>
                (fun id request principal db userManager ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse

                        let! row = db.Addresses.SingleOrDefaultAsync(fun item -> item.Id = id && item.UserId = userId)

                        if isNull row then
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.NotFound())
                        else
                            row.Name <- request.Name
                            row.Phone <- request.Phone
                            row.Province <- request.Province
                            row.City <- request.City
                            row.District <- request.District
                            row.Detail <- request.Detail
                            row.IsDefault <- request.IsDefault.Value
                            row.UpdatedAt <- DateTimeOffset.UtcNow

                            do! setAddressDefaults db userId row.Id row.IsDefault
                            let! _ = db.SaveChangesAsync()
                            let! _ = Analytics.recordActivity db userId
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.Ok(toAddressPayload row))
                    })
        )
        |> ignore

        me.MapDelete(
            "/addresses/{id:guid}",
            Func<Guid, ClaimsPrincipal, AppDbContext, UserManager<AppUser>, Task<NotFoundOrOk<_>>>
                (fun id principal db userManager ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse

                        let! row = db.Addresses.SingleOrDefaultAsync(fun item -> item.Id = id && item.UserId = userId)

                        if isNull row then
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.NotFound())
                        else
                            db.Addresses.Remove row |> ignore
                            let! _ = db.SaveChangesAsync()
                            let! _ = Analytics.recordActivity db userId
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.Ok {| deleted = true |})
                    })
        )
        |> ignore
