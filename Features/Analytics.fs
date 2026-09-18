namespace Backend

open System
open System.Collections.Concurrent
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

module Analytics =
    let private activityWriteThrottle = ConcurrentDictionary<Guid, DateTimeOffset>()
    let private activityWriteInterval = TimeSpan.FromMinutes 1.0

    let private shouldPersistActivity (userId: Guid) (now: DateTimeOffset) =
        let nextAllowedAt = now.Add activityWriteInterval
        let mutable shouldPersist = false

        activityWriteThrottle.AddOrUpdate(
            userId,
            (fun _ ->
                shouldPersist <- true
                nextAllowedAt),
            (fun _ existing ->
                if existing <= now then
                    shouldPersist <- true
                    nextAllowedAt
                else
                    existing)
        )
        |> ignore

        shouldPersist

    [<CLIMutable>]
    type PageStayRequest =
        { [<Required>]
          [<MaxLength(80)>]
          PageName: string

          [<Range(0, 3600000)>]
          DurationMs: int }

    [<CLIMutable>]
    type ButtonClickRequest =
        { [<Required>]
          [<MaxLength(80)>]
          ButtonKey: string }

    let recordActivity (db: AppDbContext) (userId: Guid) =
        task {
            let now = DateTimeOffset.UtcNow

            if not (shouldPersistActivity userId now) then
                return now
            else
                let! user = db.Users.SingleOrDefaultAsync(fun item -> item.Id = userId)

                if not (isNull user) then
                    user.LastActiveAt <- Nullable now

                let activityDate = DateOnly.FromDateTime now.UtcDateTime

                let! daily =
                    db.UserDailyActivities.SingleOrDefaultAsync(fun item ->
                        item.UserId = userId && item.ActivityDate = activityDate)

                if isNull daily then
                    db.UserDailyActivities.Add(
                        UserDailyActivityEntity(UserId = userId, ActivityDate = activityDate, LastActivityAt = now)
                    )
                    |> ignore
                else
                    daily.LastActivityAt <- now

                let! _ = db.SaveChangesAsync()
                return now
        }

    let private percentage (numerator: int) (denominator: int) =
        if denominator <= 0 then
            0.0
        else
            (float numerator / float denominator) * 100.0

    let private toDateRange (dayOffset: int) =
        let start =
            DateTimeOffset(DateTime.UtcNow.Date.AddDays(float dayOffset), TimeSpan.Zero)

        start, start.AddDays 1.0

    let private countOnlineUsers (db: AppDbContext) (onlineThreshold: DateTimeOffset) =
        db.Database
            .SqlQuery<int>(
                $"SELECT COUNT(*)::int AS \"Value\" FROM \"AspNetUsers\" WHERE last_active_at >= {onlineThreshold}"
            )
            .SingleAsync()

    let private getRetentionStats (db: AppDbContext) =
        task {
            let today = DateOnly.FromDateTime DateTimeOffset.UtcNow.UtcDateTime
            let yesterdayStart, yesterdayEnd = toDateRange -1
            let sevenDaysAgoStart, sevenDaysAgoEnd = toDateRange -7

            let nextDayCohortQuery =
                db.Users
                    .AsNoTracking()
                    .Where(fun user -> user.RegisteredAt >= yesterdayStart && user.RegisteredAt < yesterdayEnd)
                    .Select(fun user -> user.Id)

            let sevenDayCohortQuery =
                db.Users
                    .AsNoTracking()
                    .Where(fun user -> user.RegisteredAt >= sevenDaysAgoStart && user.RegisteredAt < sevenDaysAgoEnd)
                    .Select(fun user -> user.Id)

            let! nextDayCohortCount = nextDayCohortQuery.CountAsync()
            let! sevenDayCohortCount = sevenDayCohortQuery.CountAsync()

            let! nextDayRetained =
                db.UserDailyActivities
                    .AsNoTracking()
                    .Where(fun item -> item.ActivityDate = today && nextDayCohortQuery.Contains(item.UserId))
                    .Select(fun item -> item.UserId)
                    .Distinct()
                    .CountAsync()

            let! sevenDayRetained =
                db.UserDailyActivities
                    .AsNoTracking()
                    .Where(fun item -> item.ActivityDate = today && sevenDayCohortQuery.Contains(item.UserId))
                    .Select(fun item -> item.UserId)
                    .Distinct()
                    .CountAsync()

            return
                {| nextDayRetention = percentage nextDayRetained nextDayCohortCount
                   sevenDayRetention = percentage sevenDayRetained sevenDayCohortCount
                   nextDayBase = nextDayCohortCount
                   sevenDayBase = sevenDayCohortCount |}
        }

    let private getOverviewStats (db: AppDbContext) =
        task {
            let now = DateTimeOffset.UtcNow
            let today = DateOnly.FromDateTime now.UtcDateTime
            let todayStart, todayEnd = toDateRange 0

            let! onlineUsers = countOnlineUsers db (now.AddMinutes -5.0)
            let! totalUsers = db.Users.CountAsync()

            let! newUsersToday =
                db.Users.CountAsync(fun user -> user.RegisteredAt >= todayStart && user.RegisteredAt < todayEnd)

            let! dau =
                db.UserDailyActivities
                    .AsNoTracking()
                    .Where(fun item -> item.ActivityDate = today)
                    .Select(fun item -> item.UserId)
                    .Distinct()
                    .CountAsync()

            let! uv =
                db.AnalyticsPageStays
                    .AsNoTracking()
                    .Where(fun item -> item.CreatedAt >= todayStart && item.CreatedAt < todayEnd)
                    .Select(fun item -> item.UserId)
                    .Distinct()
                    .CountAsync()

            let! pv =
                db.AnalyticsPageStays.CountAsync(fun item -> item.CreatedAt >= todayStart && item.CreatedAt < todayEnd)

            let! joyClicks = db.AnalyticsButtonClicks.CountAsync(fun item -> item.ButtonKey = "joy_button")
            let! highMomentClicks = db.AnalyticsButtonClicks.CountAsync(fun item -> item.ButtonKey = "high_moment")
            let! joyNowClicks = db.AnalyticsButtonClicks.CountAsync(fun item -> item.ButtonKey = "joy_now")
            let! testClicks = db.AnalyticsButtonClicks.CountAsync(fun item -> item.ButtonKey = "test_score")

            let! postViewTotal = db.Posts.Select(fun item -> item.ViewCount).DefaultIfEmpty(0).SumAsync()
            let! postLikeTotal = db.Posts.Select(fun item -> item.LikeCount).DefaultIfEmpty(0).SumAsync()
            let! postCommentTotal = db.Posts.Select(fun item -> item.CommentCount).DefaultIfEmpty(0).SumAsync()
            let! postFavoriteTotal = db.Posts.Select(fun item -> item.FavoriteCount).DefaultIfEmpty(0).SumAsync()

            let! retention = getRetentionStats db

            return
                {| onlineUsers = onlineUsers
                   totalUsers = totalUsers
                   newUsersToday = newUsersToday
                   dau = dau
                   uv = uv
                   pv = pv
                   nextDayRetention = retention.nextDayRetention
                   sevenDayRetention = retention.sevenDayRetention
                   buttonClicks =
                    {| joyButton = joyClicks
                       highMoment = highMomentClicks
                       joyNow = joyNowClicks
                       testScore = testClicks |}
                   postMetrics =
                    {| views = postViewTotal
                       likes = postLikeTotal
                       comments = postCommentTotal
                       saves = postFavoriteTotal |} |}
        }

    let map (app: WebApplication) =
        let analytics =
            app.MapGroup "/analytics" |> EndpointValidation.enableDataAnnotationsValidation

        let metrics = app.Services.GetRequiredService<Observability.BusinessMetrics>()
        analytics.RequireAuthorization() |> ignore

        analytics.MapPost(
            "/page-stays",
            Func<PageStayRequest, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<Ok<_>>>
                (fun request principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse
                        let now = DateTimeOffset.UtcNow

                        db.AnalyticsPageStays.Add(
                            AnalyticsPageStayEntity(
                                UserId = userId,
                                PageName = request.PageName,
                                DurationMs = request.DurationMs,
                                CreatedAt = now
                            )
                        )
                        |> ignore

                        let! _ = db.SaveChangesAsync()
                        let! _ = recordActivity db userId
                        metrics.AnalyticsEvent Observability.AnalyticsEventType.PageStay
                        return TypedResults.Ok {| ok = true |}
                    })
        )
        |> ignore

        analytics.MapPost(
            "/button-clicks",
            Func<ButtonClickRequest, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<Ok<_>>>
                (fun request principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse

                        db.AnalyticsButtonClicks.Add(
                            AnalyticsButtonClickEntity(
                                UserId = userId,
                                ButtonKey = request.ButtonKey,
                                CreatedAt = DateTimeOffset.UtcNow
                            )
                        )
                        |> ignore

                        let! _ = db.SaveChangesAsync()
                        let! _ = recordActivity db userId
                        metrics.AnalyticsEvent Observability.AnalyticsEventType.ButtonClick
                        return TypedResults.Ok {| ok = true |}
                    })
        )
        |> ignore
