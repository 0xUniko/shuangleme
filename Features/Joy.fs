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

module Joy =
    [<CLIMutable>]
    type RecordJoyRequest =
        { [<Required>]
          Type: string }

    type private TaskActionDefinition =
        { Name: string
          Points: int
          DailyLimit: int option }

    type private TaskDefinition =
        { Name: string
          DailyLimit: int option
          Actions: Map<string, TaskActionDefinition> }

    let private taskDefinitionMap =
        Map
            [ "Button",
              { Name = "爽按钮"
                DailyLimit = Some 100
                Actions =
                  Map
                      [ "tap",
                        { Name = "点击"
                          Points = 1
                          DailyLimit = None }
                        "hold",
                        { Name = "长按"
                          Points = 5
                          DailyLimit = None } ] }
              "Post",
              { Name = "发帖与互动"
                DailyLimit = Some 20
                Actions =
                  Map
                      [ "created",
                        { Name = "发布帖子"
                          Points = 5
                          DailyLimit = None }
                        "liked",
                        { Name = "帖子获赞"
                          Points = 1
                          DailyLimit = None }
                        "commented",
                        { Name = "帖子获评论"
                          Points = 1
                          DailyLimit = None } ] }
              "Test",
              { Name = "完成心理测试"
                DailyLimit = None
                Actions =
                  Map
                      [ "joy",
                        { Name = "完成爽测试"
                          Points = 5
                          DailyLimit = Some 5 }
                        "unpleasant",
                        { Name = "完成不爽测试"
                          Points = 5
                          DailyLimit = Some 5 } ] } ]

    let private taskDefinitions = taskDefinitionMap |> Map.toArray |> Array.sortBy fst

    let private getTaskDefinition taskType =
        match taskDefinitionMap |> Map.tryFind taskType with
        | Some definition -> definition
        | None -> invalidArg (nameof taskType) $"Unknown joy task type: {taskType}"

    let private getTaskActionDefinition taskType actionType =
        let taskDefinition = getTaskDefinition taskType

        match taskDefinition.Actions |> Map.tryFind actionType with
        | Some definition -> taskDefinition, definition
        | None -> invalidArg (nameof actionType) $"Unknown joy action type: {actionType}"

    let private getActionPointsEarnedToday
        (db: AppDbContext)
        (userId: Guid)
        (actionType: string)
        (now: DateTimeOffset)
        =
        task {
            let dayStart, dayEnd = ChinaTime.currentDateRange now

            let! scores =
                db.JoyEvents
                    .AsNoTracking()
                    .Where(fun item ->
                        item.UserId = userId
                        && item.ActionType = actionType
                        && item.CreatedAt >= dayStart
                        && item.CreatedAt < dayEnd)
                    .Select(fun item -> item.Score)
                    .ToListAsync()

            return scores |> Seq.sum
        }

    let private getOrCreateDailyProgress
        (db: AppDbContext)
        (userId: Guid)
        (taskType: string)
        (activityDate: DateOnly)
        (now: DateTimeOffset)
        =
        task {
            let! existing =
                db.DailyTaskProgress.SingleOrDefaultAsync(fun item ->
                    item.UserId = userId
                    && item.TaskType = taskType
                    && item.ActivityDate = activityDate)

            if isNull existing then
                let created =
                    DailyTaskProgressEntity(
                        UserId = userId,
                        TaskType = taskType,
                        ActivityDate = activityDate,
                        Count = 0,
                        PointsEarned = 0,
                        UpdatedAt = now
                    )

                db.DailyTaskProgress.Add created |> ignore
                return created
            else
                return existing
        }

    type AwardResult =
        { AwardedPoints: int
          TotalToday: int
          RemainingToday: int option }

    let tryAward (db: AppDbContext) (userId: Guid) (taskType: string) (actionType: string) =
        task {
            let taskDefinition, actionDefinition = getTaskActionDefinition taskType actionType
            let now = DateTimeOffset.UtcNow
            let activityDate = ChinaTime.currentDate now

            let! progress = getOrCreateDailyProgress db userId taskType activityDate now
            let! actionPointsEarned = getActionPointsEarnedToday db userId actionType now

            let taskRemaining =
                match taskDefinition.DailyLimit with
                | Some limit -> max 0 (limit - progress.PointsEarned)
                | None -> Int32.MaxValue

            let actionRemaining =
                match actionDefinition.DailyLimit with
                | Some limit -> max 0 (limit - actionPointsEarned)
                | None -> Int32.MaxValue

            let awarded = min actionDefinition.Points (min taskRemaining actionRemaining)

            progress.Count <- progress.Count + 1
            progress.PointsEarned <- progress.PointsEarned + awarded
            progress.UpdatedAt <- now

            db.JoyEvents.Add(
                JoyEventEntity(
                    UserId = userId,
                    ActionType = actionType,
                    Score = awarded,
                    Year = ChinaTime.currentYear now,
                    CreatedAt = now
                )
            )
            |> ignore

            let! _ = db.SaveChangesAsync()

            return
                { AwardedPoints = awarded
                  TotalToday = progress.PointsEarned
                  RemainingToday =
                    taskDefinition.DailyLimit
                    |> Option.map (fun limit -> max 0 (limit - progress.PointsEarned)) }
        }

    let buildScoreSummary (db: AppDbContext) (userId: Guid) =
        task {
            let now = DateTimeOffset.UtcNow
            let year = ChinaTime.currentYear now
            let! allEvents = db.JoyEvents.AsNoTracking().Where(fun item -> item.UserId = userId).ToListAsync()

            let currentYearScore =
                allEvents
                |> Seq.filter (fun item -> item.Year = year)
                |> Seq.sumBy (fun item -> item.Score)

            let totalScore = allEvents |> Seq.sumBy (fun item -> item.Score)

            let history =
                allEvents
                |> Seq.groupBy (fun item -> item.Year)
                |> Seq.map (fun (itemYear, rows) ->
                    {| year = itemYear
                       score = rows |> Seq.sumBy (fun item -> item.Score) |})
                |> Seq.sortByDescending (fun item -> item.year)
                |> Seq.toArray

            return
                {| currentYear = year
                   currentYearScore = currentYearScore
                   totalScore = totalScore
                   joyScoreHistory = history |}
        }

    let getTaskOverview (db: AppDbContext) (userId: Guid) =
        task {
            let now = DateTimeOffset.UtcNow
            let activityDate = ChinaTime.currentDate now

            let! progressRows =
                db.DailyTaskProgress
                    .AsNoTracking()
                    .Where(fun item -> item.UserId = userId && item.ActivityDate = activityDate)
                    .ToListAsync()

            let progressMap =
                progressRows
                |> Seq.map (fun item -> item.TaskType, item.PointsEarned)
                |> Map.ofSeq

            return
                taskDefinitions
                |> Array.map (fun (taskType, item) ->
                    let progress = progressMap |> Map.tryFind taskType

                    let earned = progress |> Option.defaultValue 0

                    let actions =
                        item.Actions
                        |> Map.toArray
                        |> Seq.sortBy fst
                        |> Seq.map (fun (actionType, action) ->
                            {| actionType = actionType
                               name = action.Name
                               points = action.Points
                               dailyLimit = action.DailyLimit |})
                        |> Seq.toArray

                    {| taskType = taskType
                       name = item.Name
                       dailyLimit = item.DailyLimit
                       earnedToday = earned
                       actions = actions
                       remainingToday = item.DailyLimit |> Option.map (fun limit -> max 0 (limit - earned)) |})
        }

    let private buildClickHistoryQuery (db: AppDbContext) (userId: Guid) =
        db.JoyEvents
            .AsNoTracking()
            .Where(fun item -> item.UserId = userId && (item.ActionType = "tap" || item.ActionType = "hold"))

    let private buildMoodLog (db: AppDbContext) (userId: Guid) =
        task {
            let now = DateTimeOffset.UtcNow
            let weekFrom = now.AddDays -7.0
            let monthFrom = now.AddMonths -1
            let yearFrom = now.AddYears -1

            let clickQuery = buildClickHistoryQuery db userId

            let! weekCount = clickQuery.CountAsync(fun item -> item.CreatedAt >= weekFrom)
            let! monthCount = clickQuery.CountAsync(fun item -> item.CreatedAt >= monthFrom)
            let! yearCount = clickQuery.CountAsync(fun item -> item.CreatedAt >= yearFrom)
            let! summary = buildScoreSummary db userId

            return
                {| weekCount = weekCount
                   monthCount = monthCount
                   yearCount = yearCount
                   totalScore = summary.totalScore
                   currentYear = summary.currentYear
                   currentYearScore = summary.currentYearScore
                   joyScoreHistory = summary.joyScoreHistory |}
        }

    type private OkResult<'T> = Ok<'T>

    let map (app: WebApplication) =
        let joy = app.MapGroup "/joy" |> EndpointValidation.enableDataAnnotationsValidation
        let metrics = app.Services.GetRequiredService<Observability.BusinessMetrics>()
        joy.RequireAuthorization() |> ignore

        joy.MapPost(
            "/click",
            Func<RecordJoyRequest, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<OkResult<_>>>
                (fun request principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse

                        let actionType = request.Type
                        let! award = tryAward db userId "Button" actionType

                        let! summary = buildScoreSummary db userId
                        let! _ = Analytics.recordActivity db userId

                        if actionType = "tap" then
                            metrics.JoyInteraction Observability.JoyInteractionAction.Tap
                        else
                            metrics.JoyInteraction Observability.JoyInteractionAction.LongPress

                        return
                            TypedResults.Ok
                                {| points = award.AwardedPoints
                                   totalScore = summary.currentYearScore
                                   lifetimeScore = summary.totalScore
                                   currentYear = summary.currentYear
                                   currentYearScore = summary.currentYearScore
                                   dailyRemaining = award.RemainingToday |> Option.defaultValue 0
                                   dailyEarned = award.TotalToday |}

                    })
        )
        |> ignore

        joy.MapGet(
            "/score",
            Func<ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<Ok<_>>>(fun principal userManager db ->
                task {
                    let userId = userManager.GetUserId principal |> Guid.Parse
                    let! summary = buildScoreSummary db userId
                    let! tasks = getTaskOverview db userId
                    let! _ = Analytics.recordActivity db userId

                    return
                        TypedResults.Ok
                            {| currentYear = summary.currentYear
                               currentYearScore = summary.currentYearScore
                               totalScore = summary.totalScore
                               joyScoreHistory = summary.joyScoreHistory
                               tasks = tasks |}

                })
        )
        |> ignore

        joy.MapGet(
            "/mood-log",
            Func<ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<OkResult<_>>>(fun principal userManager db ->
                task {
                    let userId = userManager.GetUserId principal |> Guid.Parse
                    let! payload = buildMoodLog db userId
                    let! _ = Analytics.recordActivity db userId
                    return TypedResults.Ok(payload)
                })
        )
        |> ignore

        joy.MapGet(
            "/history",
            Func<Pagination.CursorQuery, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<OkResult<_>>>
                (fun pagination principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse
                        let limit = pagination.ResolvedLimit
                        let cursor = pagination.ResolvedCursor

                        let query =
                            Pagination.applyCursorFilter
                                (buildClickHistoryQuery db userId)
                                cursor
                                (fun item -> item.CreatedAt)
                                (fun item -> item.Id)

                        let! rows =
                            query
                                .OrderByDescending(fun item -> item.CreatedAt)
                                .ThenByDescending(fun item -> item.Id)
                                .Take(limit + 1)
                                .ToListAsync()

                        let hasMore, pageItems = Pagination.paginate limit rows

                        let nextCursor =
                            Pagination.buildNextCursor hasMore pageItems (fun item -> item.CreatedAt) (fun item ->
                                item.Id)

                        let! _ = Analytics.recordActivity db userId

                        return
                            TypedResults.Ok
                                {| items =
                                    pageItems
                                    |> Array.map (fun item ->
                                        {| id = item.Id
                                           clickType = item.ActionType
                                           points = item.Score
                                           createdAt = item.CreatedAt |})
                                   nextCursor = nextCursor |}

                    })
        )
        |> ignore
