namespace Backend

open System
open System.Linq
open System.Security.Claims
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Http.HttpResults
open Microsoft.AspNetCore.Identity
open Microsoft.EntityFrameworkCore
open Microsoft.Extensions.DependencyInjection

module Catalog =
    type private NotFoundOrOk<'T> = Results<NotFound, Ok<'T>>
    type private NotFoundOrOkOrProblem<'T> = Results<NotFound, Ok<'T>, ProblemHttpResult>

    let private seedCatalog (db: AppDbContext) =
        task {
            let now = DateTimeOffset.UtcNow

            let! hasBanners = db.Banners.IgnoreQueryFilters().AnyAsync()

            if not hasBanners then
                db.Banners.AddRange
                    [| BannerEntity(
                           Title = "用爽分换一次灵魂对话",
                           Subtitle = "爽分可兑换咨询师对话时长",
                           ImageUrl = "",
                           LinkType = "page",
                           LinkTarget = "/pages/home/joy-score-intro",
                           SortOrder = 0,
                           IsActive = true,
                           CreatedAt = now,
                           UpdatedAt = now
                       )
                       BannerEntity(
                           Title = "请选择你的英雄",
                           Subtitle = "去挑一个适合你的咨询师",
                           ImageUrl = "",
                           LinkType = "page",
                           LinkTarget = "/pages/community/counselor-list",
                           SortOrder = 1,
                           IsActive = true,
                           CreatedAt = now,
                           UpdatedAt = now
                       )
                       BannerEntity(
                           Title = "那些活得通透的男人，到底做对了什么？",
                           Subtitle = "凯文访谈，偷看他们的人生操作手册",
                           ImageUrl = "",
                           LinkType = "page",
                           LinkTarget = "/pages/home/activity-intro",
                           SortOrder = 2,
                           IsActive = true,
                           CreatedAt = now,
                           UpdatedAt = now
                       ) |]


            let! hasCounselors = db.Counselors.IgnoreQueryFilters().AnyAsync()

            if not hasCounselors then
                db.Counselors.AddRange
                    [| CounselorEntity(
                           Name = "Kevin",
                           Level = "中级",
                           Specialty = "两性情感 / 自我成长",
                           Bio = "我更像一个会认真听你把真实困住说清楚的人。比起标准答案，我更在意你到底想成为什么样的男人。",
                           UnlockCost = 3000,
                           Quote = "别先急着赢，先把自己活明白。",
                           SortOrder = 0,
                           IsActive = true,
                           CreatedAt = now,
                           UpdatedAt = now
                       )
                       CounselorEntity(
                           Name = "Awen",
                           Level = "高级",
                           Specialty = "人生节奏 / 男性社交",
                           Bio = "我擅长和你一起把混乱的现状拆开，看见真正卡住你的结构，然后给出能落地的下一步。",
                           UnlockCost = 5000,
                           Quote = "真正的松弛，不是躺平，是知道自己在干什么。",
                           SortOrder = 1,
                           IsActive = true,
                           CreatedAt = now,
                           UpdatedAt = now
                       )
                       CounselorEntity(
                           Name = "老袁",
                           Level = "专家级",
                           Specialty = "长期困局 / 关系模式",
                           Bio = "如果你已经在一个重复的困局里转了很久，我会和你一起找到那个总在背后发力的旧模式。",
                           UnlockCost = 10000,
                           Quote = "问题不是你不努力，而是你总在旧地图里找新出口。",
                           SortOrder = 2,
                           IsActive = true,
                           CreatedAt = now,
                           UpdatedAt = now
                       ) |]


            if not hasBanners || not hasCounselors then
                let! _ = db.SaveChangesAsync()
                ()
        }

    let private toBannerPayload (item: BannerEntity) =
        {| id = item.Id
           title = item.Title
           subtitle = item.Subtitle
           imageUrl = item.ImageUrl
           linkType = item.LinkType
           linkTarget = item.LinkTarget
           sortOrder = item.SortOrder |}

    let private toCounselorPayload (unlockedIds: Set<Guid>) (item: CounselorEntity) =
        {| id = item.Id
           name = item.Name
           level = item.Level
           specialty = item.Specialty
           bio = item.Bio
           avatarUrl = item.AvatarUrl
           wechatQr = item.WechatQr
           unlockCost = item.UnlockCost
           quote = item.Quote
           unlocked = unlockedIds.Contains item.Id
           sortOrder = item.SortOrder |}

    let map (app: WebApplication) =
        let banners =
            app.MapGroup "/banners" |> EndpointValidation.enableDataAnnotationsValidation

        let counselors =
            app.MapGroup "/counselors" |> EndpointValidation.enableDataAnnotationsValidation

        use scope = app.Services.CreateScope()
        let db = scope.ServiceProvider.GetRequiredService<AppDbContext>()
        seedCatalog db |> fun work -> work.GetAwaiter().GetResult()

        banners.RequireAuthorization() |> ignore
        counselors.RequireAuthorization() |> ignore

        banners.MapGet(
            "",
            Func<ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<Ok<_>>>(fun principal userManager db ->
                task {
                    let userId = userManager.GetUserId principal |> Guid.Parse

                    let! rows =
                        db.Banners
                            .AsNoTracking()
                            .Where(fun item -> item.IsActive)
                            .OrderBy(fun item -> item.SortOrder)
                            .ToListAsync()

                    let! _ = Analytics.recordActivity db userId
                    return TypedResults.Ok {| items = rows |> Seq.map toBannerPayload |> Seq.toArray |}
                })
        )
        |> ignore

        counselors.MapGet(
            "",
            Func<ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<Ok<_>>>(fun principal userManager db ->
                task {
                    let userId = userManager.GetUserId principal |> Guid.Parse

                    let! rows =
                        db.Counselors
                            .AsNoTracking()
                            .Where(fun item -> item.IsActive)
                            .OrderBy(fun item -> item.SortOrder)
                            .ToListAsync()

                    let! unlockIds =
                        db.CounselorUnlocks
                            .AsNoTracking()
                            .Where(fun item -> item.UserId = userId)
                            .Select(fun item -> item.CounselorId)
                            .ToListAsync()

                    let! _ = Analytics.recordActivity db userId
                    let unlockedSet = unlockIds |> Seq.toList |> Set.ofList

                    return
                        TypedResults.Ok {| items = rows |> Seq.map (toCounselorPayload unlockedSet) |> Seq.toArray |}
                })
        )
        |> ignore

        counselors.MapGet(
            "/unlocked",
            Func<ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<Ok<_>>>(fun principal userManager db ->
                task {
                    let userId = userManager.GetUserId principal |> Guid.Parse

                    let! rows =
                        query {
                            for counselor in db.Counselors do
                                join unlock in db.CounselorUnlocks on (counselor.Id = unlock.CounselorId)
                                where (unlock.UserId = userId && counselor.IsActive)
                                sortBy counselor.SortOrder
                                select counselor
                        }
                        |> fun query -> EntityFrameworkQueryableExtensions.ToListAsync query

                    let! _ = Analytics.recordActivity db userId
                    let unlockedIds = rows |> Seq.map (fun item -> item.Id) |> Seq.toList |> Set.ofList

                    return
                        TypedResults.Ok {| items = rows |> Seq.map (toCounselorPayload unlockedIds) |> Seq.toArray |}
                })
        )
        |> ignore

        counselors.MapGet(
            "/{id:guid}",
            Func<Guid, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<NotFoundOrOk<_>>>
                (fun id principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse

                        let! counselor =
                            db.Counselors
                                .AsNoTracking()
                                .SingleOrDefaultAsync(fun item -> item.Id = id && item.IsActive)

                        if isNull counselor then
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.NotFound())
                        else
                            let! unlocked =
                                db.CounselorUnlocks.AnyAsync(fun item -> item.UserId = userId && item.CounselorId = id)

                            let! _ = Analytics.recordActivity db userId

                            return
                                NotFoundOrOk<_>
                                    .op_Implicit (
                                        TypedResults.Ok(
                                            toCounselorPayload
                                                (Set.ofList
                                                    [ if unlocked then
                                                          id ])
                                                counselor
                                        )
                                    )
                    })
        )
        |> ignore

        counselors.MapPost(
            "/{id:guid}/unlock",
            Func<Guid, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<NotFoundOrOkOrProblem<_>>>
                (fun id principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse

                        let! counselor = db.Counselors.SingleOrDefaultAsync(fun item -> item.Id = id && item.IsActive)

                        if isNull counselor then
                            return NotFoundOrOkOrProblem<_>.op_Implicit (TypedResults.NotFound())
                        else
                            let! existing =
                                db.CounselorUnlocks.SingleOrDefaultAsync(fun item ->
                                    item.UserId = userId && item.CounselorId = id)

                            if not (isNull existing) then
                                let! summary = Joy.buildScoreSummary db userId

                                return
                                    NotFoundOrOkOrProblem<_>
                                        .op_Implicit (
                                            TypedResults.Ok
                                                {| success = true
                                                   remainingScore = summary.currentYearScore |}

                                        )
                            else
                                let! summary = Joy.buildScoreSummary db userId

                                if summary.currentYearScore < counselor.UnlockCost then
                                    return
                                        NotFoundOrOkOrProblem<_>
                                            .op_Implicit (
                                                TypedResults.Problem(
                                                    statusCode = 409,
                                                    title = "not enough joy score",
                                                    detail = "爽分不足，无法解锁该咨询师"
                                                )
                                            )
                                else
                                    db.CounselorUnlocks.Add(
                                        CounselorUnlockEntity(
                                            UserId = userId,
                                            CounselorId = id,
                                            Cost = counselor.UnlockCost,
                                            UnlockedAt = DateTimeOffset.UtcNow
                                        )
                                    )
                                    |> ignore

                                    db.JoyEvents.Add(
                                        JoyEventEntity(
                                            UserId = userId,
                                            ActionType = "counselor_unlock",
                                            Score = -counselor.UnlockCost,
                                            Year = ChinaTime.currentYear DateTimeOffset.UtcNow,
                                            CreatedAt = DateTimeOffset.UtcNow
                                        )
                                    )
                                    |> ignore

                                    let! _ = db.SaveChangesAsync()
                                    let! refreshed = Joy.buildScoreSummary db userId
                                    let! _ = Analytics.recordActivity db userId

                                    return
                                        NotFoundOrOkOrProblem<_>
                                            .op_Implicit (
                                                TypedResults.Ok
                                                    {| success = true
                                                       remainingScore = refreshed.currentYearScore |}

                                            )
                    })
        )
        |> ignore
