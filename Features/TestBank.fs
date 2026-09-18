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

module TestBank =
    type private NotFoundOrOk<'T> = Results<NotFound, Ok<'T>>
    type private NotFoundOrOkOrProblem<'T> = Results<NotFound, Ok<'T>, ProblemHttpResult>

    type private NotFoundOrOkOrProblemOrValidation<'T> = Results<NotFound, Ok<'T>, ProblemHttpResult, ValidationProblem>

    type private DbTestQuestion = Backend.TestQuestion
    type private DbResultLevel = Backend.ResultLevel
    type private DbTestAnswer = Backend.TestAnswer

    [<CLIMutable>]
    type AnswerRequest =
        { [<Required>]
          QuestionId: string

          [<Required>]
          SelectedOption: string }

    let private toResizeArray (items: seq<'T>) = ResizeArray<'T>(items)

    let private buildQuestion (prefix: string) (index: int) (prompt: string) (scores: int array) : DbTestQuestion =
        { Id = $"{prefix}-{index + 1}"
          Order = index + 1
          Text = prompt
          Options =
            [| { Label = "A"
                 Text = "完全不符合"
                 Score = scores[0] }
               { Label = "B"
                 Text = "有点像"
                 Score = scores[1] }
               { Label = "C"
                 Text = "比较符合"
                 Score = scores[2] }
               { Label = "D"
                 Text = "非常符合"
                 Score = scores[3] } |] }

    let private joyQuestions: DbTestQuestion array =
        [| "最近两周里，我能明显感受到日常小事带来的轻松愉悦。"
           "即使很忙，我也能给自己留出一点舒服的时间。"
           "我愿意主动记录或分享让我开心的时刻。"
           "我能比较快地从疲惫中恢复过来。"
           "我对接下来的生活有期待感。"
           "我会觉得自己正在往更好的方向走。"
           "我能发现身边值得感谢的人和事。"
           "我的身体状态通常支持我去做想做的事。"
           "我能感受到被理解或被支持。"
           "我愿意为自己创造一点仪式感。"
           "我面对压力时，仍能保留一点幽默感。"
           "我对自己的选择整体是认可的。"
           "我会主动安排让自己恢复能量的活动。"
           "我大多数时候都觉得生活是有弹性的。"
           "我能找到让自己重新振作的方式。"
           "我对未来一年有明确想要靠近的状态。"
           "我觉得自己值得过更舒展的生活。"
           "我做完一件事后，会允许自己庆祝一下。"
           "我能对外界评价保持一定距离。"
           "总体来说，我最近活得还挺有劲头。" |]
        |> Array.mapi (fun index prompt -> buildQuestion "joy" index prompt [| 1; 2; 3; 4 |])

    let private unpleasantQuestions: DbTestQuestion array =
        [| "最近两周里，我经常提不起劲。"
           "我会反复回想让自己不舒服的事情。"
           "我对很多事情失去了兴趣。"
           "我很难真正放松下来。"
           "我会觉得自己一直被压力追着走。"
           "我常常处在烦躁或易怒状态。"
           "我觉得睡一觉也恢复不过来。"
           "我会突然觉得一切都没意思。"
           "我容易因为小事就陷入自责。"
           "我会避免和别人说自己的真实状态。"
           "我总觉得脑子停不下来。"
           "我最近对未来有点悲观。"
           "我会觉得身边的人不太理解我。"
           "我经常硬撑，不知道怎么求助。"
           "我最近会把很多责任都压在自己身上。"
           "我很难把注意力放回当下。"
           "我会因为疲惫而回避重要的事。"
           "我对自己的评价最近偏低。"
           "我经常觉得身体和精神同时绷着。"
           "我会担心自己一直这样下去。"
           "我觉得情绪已经影响到生活节奏。"
           "我需要花很大力气才能维持日常。"
           "我会因为一点挫折就整个人泄气。"
           "我近期很少真心觉得轻松。"
           "总体来说，我最近不太爽。" |]
        |> Array.mapi (fun index prompt -> buildQuestion "unpleasant" index prompt [| 0; 1; 2; 3 |])

    let private joyLevels: DbResultLevel array =
        [| { MinScore = 20
             MaxScore = 35
             Title = "低感区"
             Subtitle = "最近像是在硬撑，爽感比较稀薄"
             InnerMonologues = [| "最近没什么值得高兴的。"; "先把今天过完再说。"; "我知道自己该调整，但没有力气。" |]
             Analysis = "你的爽感并没有消失，只是被疲惫、压力和惯性盖住了。现在更重要的是先止损，而不是逼自己立刻热爱生活。"
             ActionPlan =
               [| { Day = 1
                    Title = "减负"
                    Description = "删掉一个今天并不必须完成的任务。" }
                  { Day = 2
                    Title = "补觉"
                    Description = "让自己提前半小时离开屏幕。" }
                  { Day = 3
                    Title = "晒太阳"
                    Description = "白天出门走 15 分钟。" }
                  { Day = 4
                    Title = "补水"
                    Description = "认真喝完两大杯水。" }
                  { Day = 5
                    Title = "联系"
                    Description = "给一个让你安心的人发消息。" }
                  { Day = 6
                    Title = "暂停"
                    Description = "给自己留 20 分钟什么都不安排。" }
                  { Day = 7
                    Title = "复盘"
                    Description = "写下这周哪一个瞬间稍微好了一点。" } |] }
           { MinScore = 36
             MaxScore = 50
             Title = "暗爽区"
             Subtitle = "有爽感，但不稳定"
             InnerMonologues = [| "偶尔会爽一下，但不持久。"; "我知道怎么开心，可最近用不上。"; "只差一点，我就能顺起来。" |]
             Analysis = "你的状态并不差，说明你已经具备恢复爽感的基础。现在要做的是把零散的开心，变成可重复的生活节奏。"
             ActionPlan =
               [| { Day = 1
                    Title = "记录"
                    Description = "晚上写下 1 个让你轻松的瞬间。" }
                  { Day = 2
                    Title = "走动"
                    Description = "把一段通勤改成步行。" }
                  { Day = 3
                    Title = "社交"
                    Description = "主动约一个聊得来的朋友。" }
                  { Day = 4
                    Title = "奖励"
                    Description = "完成工作后给自己一个小奖励。" }
                  { Day = 5
                    Title = "换景"
                    Description = "去一个没去过的附近角落。" }
                  { Day = 6
                    Title = "整理"
                    Description = "收拾一个你最常待的区域。" }
                  { Day = 7
                    Title = "固定"
                    Description = "挑一个最有效的动作，下周继续。" } |] }
           { MinScore = 51
             MaxScore = 65
             Title = "稳定爽区"
             Subtitle = "你已经有比较可靠的自我恢复能力"
             InnerMonologues = [| "最近整体还行。"; "我大多数时候能把自己拉回来。"; "生活虽然忙，但不至于失控。" |]
             Analysis = "你已经建立起一定的爽感来源和恢复路径。接下来要做的是守住节奏，并把这种状态扩展到更多场景。"
             ActionPlan =
               [| { Day = 1
                    Title = "放大"
                    Description = "把一个让你舒服的习惯延长 10 分钟。" }
                  { Day = 2
                    Title = "分享"
                    Description = "把一个最近的高光时刻发出来。" }
                  { Day = 3
                    Title = "运动"
                    Description = "完成一次中等强度运动。" }
                  { Day = 4
                    Title = "输入"
                    Description = "看一篇真正让你受启发的内容。" }
                  { Day = 5
                    Title = "表达"
                    Description = "明确说出一次你的需求。" }
                  { Day = 6
                    Title = "留白"
                    Description = "给日程空出 1 小时不被打扰。" }
                  { Day = 7
                    Title = "升级"
                    Description = "为自己设计下周一个更爽的安排。" } |] }
           { MinScore = 66
             MaxScore = 75
             Title = "高爽区"
             Subtitle = "状态在线，你正在主动掌控生活"
             InnerMonologues = [| "最近真的挺顺。"; "我知道什么东西对我有用。"; "我在往自己想要的状态靠近。" |]
             Analysis = "你现在的核心优势是能量和掌控感。比起继续冲，更重要的是让这种状态可持续，而不是在高位透支。"
             ActionPlan =
               [| { Day = 1
                    Title = "巩固"
                    Description = "复盘最近最有效的三个习惯。" }
                  { Day = 2
                    Title = "带人"
                    Description = "鼓励一个状态一般的朋友。" }
                  { Day = 3
                    Title = "挑战"
                    Description = "给自己加一个有点难度的小目标。" }
                  { Day = 4
                    Title = "沉淀"
                    Description = "写下你现在最认可自己的地方。" }
                  { Day = 5
                    Title = "关机"
                    Description = "安排一段完全离线的时间。" }
                  { Day = 6
                    Title = "创造"
                    Description = "做一件输出型的事。" }
                  { Day = 7
                    Title = "守住"
                    Description = "列出你绝不想再退回去的旧状态。" } |] }
           { MinScore = 76
             MaxScore = 80
             Title = "爆发区"
             Subtitle = "你现在的爽感非常强，像在发光"
             InnerMonologues = [| "这阵子是真的爽。"; "我能感受到自己整个人在打开。"; "现在的我，很有生命力。" |]
             Analysis = "你当前的状态非常饱满，这很难得。接下来不只是享受它，还要把它变成你可以反复回来的能力。"
             ActionPlan =
               [| { Day = 1
                    Title = "定锚"
                    Description = "记下最近最爽的三个画面。" }
                  { Day = 2
                    Title = "庆祝"
                    Description = "认真庆祝一次自己的阶段成果。" }
                  { Day = 3
                    Title = "连接"
                    Description = "把你的好状态传递给别人。" }
                  { Day = 4
                    Title = "沉淀"
                    Description = "总结你为什么会走到现在这一步。" }
                  { Day = 5
                    Title = "照顾"
                    Description = "安排一次恢复型休息，防止透支。" }
                  { Day = 6
                    Title = "放大"
                    Description = "尝试一个一直想做的新鲜体验。" }
                  { Day = 7
                    Title = "续航"
                    Description = "为下个月设计一个持续爽的计划。" } |] } |]

    let private unpleasantLevels: DbResultLevel array =
        [| { MinScore = 0
             MaxScore = 15
             Title = "轻微不爽"
             Subtitle = "整体可控，但有一点堵"
             InnerMonologues = [| "最近有点烦，但还能消化。"; "不至于崩，就是不太舒展。"; "我知道自己还撑得住。" |]
             Analysis = "你的不爽感存在，但还没有形成明显的拖拽。及时处理这些小卡点，可以避免它们慢慢堆大。"
             ActionPlan =
               [| { Day = 1
                    Title = "定位"
                    Description = "写下最近最烦的三件小事。" }
                  { Day = 2
                    Title = "切断"
                    Description = "停掉一个明显消耗你的信息源。" }
                  { Day = 3
                    Title = "走动"
                    Description = "出门散步 20 分钟。" }
                  { Day = 4
                    Title = "表达"
                    Description = "把一件憋着的事说清楚。" }
                  { Day = 5
                    Title = "整理"
                    Description = "把工位或房间收拾干净。" }
                  { Day = 6
                    Title = "早睡"
                    Description = "给自己一次完整睡眠。" }
                  { Day = 7
                    Title = "替换"
                    Description = "用一个更轻松的安排替换旧习惯。" } |] }
           { MinScore = 16
             MaxScore = 30
             Title = "轻中度不爽"
             Subtitle = "烦闷感开始变成持续背景音"
             InnerMonologues = [| "最近总是有点顶着。"; "事情不算大，但一直压着我。"; "我有点累，也有点烦。" |]
             Analysis = "你的不爽已经在持续影响能量分配。现在需要主动做减法，把最耗你的部分先压下来。"
             ActionPlan =
               [| { Day = 1
                    Title = "列单"
                    Description = "列出最消耗你的五件事，只保留最必要的。" }
                  { Day = 2
                    Title = "暂停"
                    Description = "留出 30 分钟不接消息。" }
                  { Day = 3
                    Title = "倾诉"
                    Description = "找一个可信任的人说说近况。" }
                  { Day = 4
                    Title = "运动"
                    Description = "做一次能出汗的运动。" }
                  { Day = 5
                    Title = "吃饭"
                    Description = "好好吃一顿热的。" }
                  { Day = 6
                    Title = "断网"
                    Description = "睡前一小时不刷手机。" }
                  { Day = 7
                    Title = "复盘"
                    Description = "确认哪一个动作最能减轻你的堵塞感。" } |] }
           { MinScore = 31
             MaxScore = 45
             Title = "中度不爽"
             Subtitle = "情绪已经明显影响到生活节奏"
             InnerMonologues = [| "我好像一直在硬扛。"; "最近做什么都费劲。"; "我知道自己状态不对。" |]
             Analysis = "你已经不是简单地心烦了，不爽感正在侵蚀生活秩序。先恢复基本节奏，比追求效率更重要。"
             ActionPlan =
               [| { Day = 1
                    Title = "减压"
                    Description = "把这周最低优先级的一件事直接取消。" }
                  { Day = 2
                    Title = "出门"
                    Description = "白天晒太阳 20 分钟。" }
                  { Day = 3
                    Title = "求助"
                    Description = "明确告诉一个人你最近状态一般。" }
                  { Day = 4
                    Title = "补给"
                    Description = "认真吃饭、补水、早点休息。" }
                  { Day = 5
                    Title = "停机"
                    Description = "给自己半天低刺激环境。" }
                  { Day = 6
                    Title = "记录"
                    Description = "把最反复出现的烦躁点记下来。" }
                  { Day = 7
                    Title = "决定"
                    Description = "确定一件你必须调整的现实问题。" } |] }
           { MinScore = 46
             MaxScore = 60
             Title = "中重度不爽"
             Subtitle = "你已经在明显承受情绪负荷"
             InnerMonologues = [| "我最近真的扛得很吃力。"; "很多事情都让我喘不过气。"; "我需要有人帮我一起理顺。" |]
             Analysis = "你的状态已经到了需要认真照顾自己的阶段。请把恢复和支持系统摆到优先级前面，不要继续只靠硬扛。"
             ActionPlan =
               [| { Day = 1
                    Title = "松绑"
                    Description = "主动请掉一个非必要任务。" }
                  { Day = 2
                    Title = "联系"
                    Description = "联系一个你愿意信任的人。" }
                  { Day = 3
                    Title = "照顾"
                    Description = "安排一次真正能放松的休息。" }
                  { Day = 4
                    Title = "隔离"
                    Description = "远离让你持续焦虑的信息流。" }
                  { Day = 5
                    Title = "记录"
                    Description = "写下最近最重的情绪触发点。" }
                  { Day = 6
                    Title = "支持"
                    Description = "考虑寻求专业支持或咨询。" }
                  { Day = 7
                    Title = "复盘"
                    Description = "确认哪些现实问题正在长期压着你。" } |] }
           { MinScore = 61
             MaxScore = 75
             Title = "重度不爽"
             Subtitle = "你需要先把自己稳住，再谈别的"
             InnerMonologues = [| "我已经快没有余力了。"; "现在真的很难。"; "我需要先被接住。" |]
             Analysis = "你当前的状态已经非常吃力。请优先保证睡眠、饮食和支持系统，同时尽快考虑和专业人士聊一聊。"
             ActionPlan =
               [| { Day = 1
                    Title = "减负"
                    Description = "先停掉最压垮你的一个外部要求。" }
                  { Day = 2
                    Title = "陪伴"
                    Description = "不要一个人扛，主动找人待在一起。" }
                  { Day = 3
                    Title = "稳定"
                    Description = "规律吃饭、补水、休息。" }
                  { Day = 4
                    Title = "远离"
                    Description = "离开最让你窒息的环境一会儿。" }
                  { Day = 5
                    Title = "表达"
                    Description = "诚实告诉别人你现在不太行。" }
                  { Day = 6
                    Title = "预约"
                    Description = "联系专业支持渠道或咨询师。" }
                  { Day = 7
                    Title = "继续"
                    Description = "只做最基础的照顾，不要求自己立刻好起来。" } |] } |]

    let private seedDefinitions (db: AppDbContext) =
        task {
            let! existing = db.TestDefinitions.IgnoreQueryFilters().AnyAsync()

            if not existing then
                let now = DateTimeOffset.UtcNow

                db.TestDefinitions.AddRange
                    [| new TestDefinitionEntity(
                           TestType = "joy",
                           Title = "爽度测试",
                           Questions = toResizeArray joyQuestions,
                           ResultLevels = toResizeArray joyLevels,
                           DailyLimit = 1,
                           PointsPerCompletion = 5,
                           IsActive = true,
                           CreatedAt = now,
                           UpdatedAt = now
                       )
                       new TestDefinitionEntity(
                           TestType = "unpleasant",
                           Title = "不爽度测试",
                           Questions = toResizeArray unpleasantQuestions,
                           ResultLevels = toResizeArray unpleasantLevels,
                           DailyLimit = 1,
                           PointsPerCompletion = 5,
                           IsActive = true,
                           CreatedAt = now,
                           UpdatedAt = now
                       ) |]

                let! _ = db.SaveChangesAsync()
                ()
        }

    let private parseQuestions (row: TestDefinitionEntity) =
        if isNull row.Questions then
            [||]
        else
            row.Questions |> Seq.toArray

    let private parseLevels (row: TestDefinitionEntity) =
        if isNull row.ResultLevels then
            [||]
        else
            row.ResultLevels |> Seq.toArray

    let private parseAnswers (row: TestRecordEntity) =
        if isNull row.Answers then
            [||]
        else
            row.Answers |> Seq.toArray

    let private parseResult (row: TestRecordEntity) = row.Result

    let private findDefinitionByType (db: AppDbContext) (testType: string) =
        db.TestDefinitions.SingleOrDefaultAsync(fun item -> item.IsActive && item.TestType = testType)

    let private isWithinDateRange
        (dayStart: DateTimeOffset)
        (dayEnd: DateTimeOffset)
        (completedAt: Nullable<DateTimeOffset>)
        =
        match Db.toOption completedAt with
        | Some value -> value >= dayStart && value < dayEnd
        | None -> false

    let private tryFindTodayCompletedRecord (db: AppDbContext) (userId: Guid) (testType: string) (now: DateTimeOffset) =
        task {
            let dayStart, dayEnd = ChinaTime.currentDateRange now

            let! rows =
                db.TestRecords
                    .AsNoTracking()
                    .Where(fun item -> item.UserId = userId && item.TestType = testType && item.Completed)
                    .OrderByDescending(fun item -> item.CompletedAt)
                    .ToListAsync()

            return
                rows
                |> Seq.tryFind (fun item -> isWithinDateRange dayStart dayEnd item.CompletedAt)
        }

    let private toTestSummaryPayload (record: TestRecordEntity) (definition: TestDefinitionEntity) =
        let questions = parseQuestions definition
        let answers = parseAnswers record

        {| recordId = record.Id
           testType = definition.TestType
           title = definition.Title
           completed = record.Completed
           answeredCount = answers.Length
           totalQuestions = questions.Length
           startedAt = record.StartedAt
           completedAt = Db.toOption record.CompletedAt |}

    let private toResultPayload (row: TestRecordEntity) =
        let result = parseResult row

        {| id = row.Id
           testType = row.TestType
           totalScore = row.TotalScore
           resultLevel = row.ResultLevel
           resultTitle = row.ResultTitle
           completed = row.Completed
           startedAt = row.StartedAt
           completedAt = Db.toOption row.CompletedAt
           result =
            if isNull (box result) then
                null
            else
                box
                    {| title = result.Title
                       subtitle = result.Subtitle
                       innerMonologues = result.InnerMonologues
                       analysis = result.Analysis
                       actionPlan = result.ActionPlan
                       minScore = result.MinScore
                       maxScore = result.MaxScore |} |}

    let private getOrCreateActiveRecord (db: AppDbContext) (userId: Guid) (definition: TestDefinitionEntity) =
        task {
            let! existing =
                db.TestRecords.SingleOrDefaultAsync(fun item ->
                    item.UserId = userId
                    && item.TestType = definition.TestType
                    && not item.Completed)

            if isNull existing then
                let now = DateTimeOffset.UtcNow
                let emptyAnswers = ResizeArray<DbTestAnswer>()

                let created =
                    TestRecordEntity(
                        UserId = userId,
                        TestId = definition.Id,
                        TestType = definition.TestType,
                        Answers = emptyAnswers,
                        Completed = false,
                        StartedAt = now,
                        UpdatedAt = now
                    )

                db.TestRecords.Add created |> ignore
                let! _ = db.SaveChangesAsync()
                return created
            else
                return existing
        }

    let private questionScoreMap (definition: TestDefinitionEntity) =
        parseQuestions definition
        |> Seq.map (fun question ->
            let optionMap =
                question.Options |> Seq.map (fun option -> option.Label, option) |> Map.ofSeq

            question.Id, optionMap)
        |> Map.ofSeq

    let private findMatchedLevel (definition: TestDefinitionEntity) (score: int) =
        parseLevels definition
        |> Array.tryFind (fun level -> score >= level.MinScore && score <= level.MaxScore)

    let map (app: WebApplication) =
        let tests =
            app.MapGroup "/tests" |> EndpointValidation.enableDataAnnotationsValidation

        use scope = app.Services.CreateScope()
        let db = scope.ServiceProvider.GetRequiredService<AppDbContext>()
        seedDefinitions db |> fun work -> work.GetAwaiter().GetResult()

        tests.RequireAuthorization() |> ignore

        tests.MapGet(
            "",
            Func<ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<Ok<_>>>(fun principal userManager db ->
                task {
                    let userId = userManager.GetUserId principal |> Guid.Parse
                    let now = DateTimeOffset.UtcNow
                    let dayStart, dayEnd = ChinaTime.currentDateRange now

                    let! definitions =
                        db.TestDefinitions
                            .AsNoTracking()
                            .Where(fun item -> item.IsActive)
                            .OrderBy(fun item -> item.TestType)
                            .ToListAsync()

                    let! records =
                        db.TestRecords
                            .AsNoTracking()
                            .Where(fun item -> item.UserId = userId)
                            .OrderByDescending(fun item -> item.UpdatedAt)
                            .ToListAsync()

                    let activeByType =
                        records
                        |> Seq.filter (fun item -> not item.Completed)
                        |> Seq.groupBy (fun item -> item.TestType)
                        |> Seq.map (fun (testType, rows) -> testType, rows |> Seq.head)
                        |> Map.ofSeq

                    let todayCompletedByType =
                        records
                        |> Seq.filter (fun item ->
                            item.Completed && isWithinDateRange dayStart dayEnd item.CompletedAt)
                        |> Seq.groupBy (fun item -> item.TestType)
                        |> Seq.map (fun (testType, rows) -> testType, rows |> Seq.head)
                        |> Map.ofSeq

                    let items =
                        definitions
                        |> Seq.map (fun definition ->
                            let questions = parseQuestions definition
                            let activeRecord = activeByType |> Map.tryFind definition.TestType
                            let todayCompleted = todayCompletedByType |> Map.tryFind definition.TestType

                            let progress =
                                match activeRecord, todayCompleted with
                                | _, Some row ->
                                    {| status = "completed"
                                       recordId = string row.Id
                                       answeredCount = questions.Length
                                       totalQuestions = questions.Length
                                       completedAt =
                                        match Db.toOption row.CompletedAt with
                                        | Some value -> box value
                                        | None -> null |}
                                | Some row, None ->
                                    let answers = parseAnswers row

                                    {| status = "in_progress"
                                       recordId = string row.Id
                                       answeredCount = answers.Length
                                       totalQuestions = questions.Length
                                       completedAt = null |}
                                | None, None ->
                                    {| status = "not_started"
                                       recordId = null
                                       answeredCount = 0
                                       totalQuestions = questions.Length
                                       completedAt = null |}

                            {| testType = definition.TestType
                               title = definition.Title
                               dailyLimit = definition.DailyLimit
                               pointsPerCompletion = definition.PointsPerCompletion
                               progress = progress |})
                        |> Seq.toArray

                    let! _ = Analytics.recordActivity db userId
                    return TypedResults.Ok {| items = items |}
                })
        )
        |> ignore

        tests.MapGet(
            "/{testType}",
            Func<string, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<NotFoundOrOk<_>>>
                (fun testType principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse
                        let now = DateTimeOffset.UtcNow
                        let! definition = findDefinitionByType db testType

                        if isNull definition then
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.NotFound())
                        else
                            let questions = parseQuestions definition

                            let! activeRecord =
                                db.TestRecords
                                    .AsNoTracking()
                                    .SingleOrDefaultAsync(fun item ->
                                        item.UserId = userId && item.TestType = testType && not item.Completed)

                            let! todayCompleted = tryFindTodayCompletedRecord db userId testType now

                            let answers =
                                if isNull activeRecord then
                                    [||]
                                else
                                    parseAnswers activeRecord

                            let status, recordId, answeredCount =
                                match isNull activeRecord, todayCompleted with
                                | _, Some row -> "completed", string row.Id, questions.Length
                                | false, None -> "in_progress", string activeRecord.Id, answers.Length
                                | true, None -> "not_started", null, 0

                            let questionItems =
                                questions
                                |> Array.map (fun question ->
                                    {| id = question.Id
                                       order = question.Order
                                       text = question.Text
                                       options =
                                        question.Options
                                        |> Array.map (fun option ->
                                            {| label = option.Label
                                               text = option.Text |}) |})

                            let answerItems =
                                answers
                                |> Array.map (fun item ->
                                    {| questionId = item.QuestionId
                                       selectedOption = item.SelectedOption |})

                            let payload =
                                {| testType = definition.TestType
                                   title = definition.Title
                                   status = status
                                   dailyLimit = definition.DailyLimit
                                   pointsPerCompletion = definition.PointsPerCompletion
                                   recordId = recordId
                                   answeredCount = answeredCount
                                   totalQuestions = questions.Length
                                   questions = questionItems
                                   answers = answerItems |}

                            let! _ = Analytics.recordActivity db userId
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.Ok payload)
                    })
        )
        |> ignore

        tests.MapPost(
            "/{testType}/start",
            Func<string, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<NotFoundOrOkOrProblem<_>>>
                (fun testType principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse
                        let! definition = findDefinitionByType db testType

                        if isNull definition then
                            return NotFoundOrOkOrProblem<_>.op_Implicit (TypedResults.NotFound())
                        else
                            let! todayCompleted =
                                tryFindTodayCompletedRecord db userId definition.TestType DateTimeOffset.UtcNow

                            match todayCompleted with
                            | Some _ ->
                                return
                                    NotFoundOrOkOrProblem<_>
                                        .op_Implicit (
                                            TypedResults.Problem(
                                                statusCode = 409,
                                                title = "today limit reached",
                                                detail = "今天已经完成过该测试"
                                            )
                                        )
                            | None ->
                                let! activeRecord =
                                    db.TestRecords.SingleOrDefaultAsync(fun item ->
                                        item.UserId = userId
                                        && item.TestType = definition.TestType
                                        && not item.Completed)

                                if not (isNull activeRecord) then
                                    let! _ = Analytics.recordActivity db userId

                                    return
                                        NotFoundOrOkOrProblem<_>
                                            .op_Implicit (
                                                TypedResults.Ok(toTestSummaryPayload activeRecord definition)
                                            )
                                else
                                    let! record = getOrCreateActiveRecord db userId definition
                                    let! _ = Analytics.recordActivity db userId

                                    return
                                        NotFoundOrOkOrProblem<_>
                                            .op_Implicit (TypedResults.Ok(toTestSummaryPayload record definition))
                    })
        )
        |> ignore

        tests.MapPut(
            "/{testType}/answer",
            Func<
                string,
                AnswerRequest,
                ClaimsPrincipal,
                UserManager<AppUser>,
                AppDbContext,
                Task<NotFoundOrOkOrProblemOrValidation<_>>
             >
                (fun testType request principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse
                        let! definition = findDefinitionByType db testType

                        if isNull definition then
                            return NotFoundOrOkOrProblemOrValidation<_>.op_Implicit (TypedResults.NotFound())
                        else
                            let! todayCompleted =
                                tryFindTodayCompletedRecord db userId definition.TestType DateTimeOffset.UtcNow

                            match todayCompleted with
                            | Some _ ->
                                return
                                    NotFoundOrOkOrProblemOrValidation<_>
                                        .op_Implicit (
                                            TypedResults.Problem(
                                                statusCode = 409,
                                                title = "today limit reached",
                                                detail = "今天已经完成过该测试"
                                            )
                                        )
                            | None ->
                                let! existingRecord =
                                    db.TestRecords.SingleOrDefaultAsync(fun item ->
                                        item.UserId = userId
                                        && item.TestType = definition.TestType
                                        && not item.Completed)

                                let! record =
                                    if not (isNull existingRecord) then
                                        Task.FromResult existingRecord
                                    else
                                        getOrCreateActiveRecord db userId definition

                                let questions = questionScoreMap definition
                                let questionId = request.QuestionId
                                let optionLabel = request.SelectedOption

                                match questions |> Map.tryFind questionId with
                                | None ->
                                    return
                                        NotFoundOrOkOrProblemOrValidation<_>
                                            .op_Implicit (
                                                TypedResults.ValidationProblem(
                                                    dict [ "questionId", [| "question not found" |] ]
                                                )
                                            )
                                | Some options ->
                                    match options |> Map.tryFind optionLabel with
                                    | None ->
                                        return
                                            NotFoundOrOkOrProblemOrValidation<_>
                                                .op_Implicit (
                                                    TypedResults.ValidationProblem(
                                                        dict [ "selectedOption", [| "option not found" |] ]
                                                    )
                                                )
                                    | Some selected ->
                                        let currentAnswers = parseAnswers record |> ResizeArray

                                        let existingIndex =
                                            currentAnswers
                                            |> Seq.tryFindIndex (fun item -> item.QuestionId = questionId)

                                        let answer =
                                            { QuestionId = questionId
                                              SelectedOption = optionLabel
                                              Score = selected.Score }

                                        match existingIndex with
                                        | Some index -> currentAnswers[index] <- answer
                                        | None -> currentAnswers.Add answer

                                        let orderedQuestions = parseQuestions definition

                                        let ordered =
                                            currentAnswers
                                            |> Seq.sortBy (fun item ->
                                                orderedQuestions
                                                |> Array.tryFind (fun question -> question.Id = item.QuestionId)
                                                |> Option.map (fun question -> question.Order)
                                                |> Option.defaultValue Int32.MaxValue)
                                            |> Seq.toArray

                                        record.Answers <- toResizeArray ordered
                                        record.UpdatedAt <- DateTimeOffset.UtcNow
                                        let! _ = db.SaveChangesAsync()
                                        let! _ = Analytics.recordActivity db userId

                                        return
                                            NotFoundOrOkOrProblemOrValidation<_>
                                                .op_Implicit (
                                                    TypedResults.Ok
                                                        {| recordId = record.Id
                                                           answeredCount = ordered.Length
                                                           totalQuestions = orderedQuestions.Length |}

                                                )
                    })
        )
        |> ignore

        tests.MapPost(
            "/{testType}/complete",
            Func<string, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<NotFoundOrOkOrProblem<_>>>
                (fun testType principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse
                        let! definition = findDefinitionByType db testType

                        if isNull definition then
                            return NotFoundOrOkOrProblem<_>.op_Implicit (TypedResults.NotFound())
                        else
                            let! record =
                                db.TestRecords.SingleOrDefaultAsync(fun item ->
                                    item.UserId = userId && item.TestType = testType && not item.Completed)

                            if isNull record then
                                return
                                    NotFoundOrOkOrProblem<_>
                                        .op_Implicit (
                                            TypedResults.Problem(statusCode = 409, title = "test not started")
                                        )
                            else
                                let answers = parseAnswers record
                                let questions = parseQuestions definition

                                if answers.Length <> questions.Length then
                                    return
                                        NotFoundOrOkOrProblem<_>
                                            .op_Implicit (
                                                TypedResults.Problem(statusCode = 409, title = "test not completed")
                                            )
                                else
                                    let now = DateTimeOffset.UtcNow
                                    let dayStart, dayEnd = ChinaTime.currentDateRange now

                                    let! todayCompletedCount =
                                        db.Database
                                            .SqlQuery<int>(
                                                $"SELECT COUNT(*)::int AS \"Value\" FROM test_records WHERE user_id = {userId} AND test_type = {testType} AND completed = TRUE AND completed_at >= {dayStart} AND completed_at < {dayEnd}"
                                            )
                                            .SingleAsync()

                                    if todayCompletedCount > 0 then
                                        return
                                            NotFoundOrOkOrProblem<_>
                                                .op_Implicit (
                                                    TypedResults.Problem(
                                                        statusCode = 409,
                                                        title = "today limit reached",
                                                        detail = "今天已经完成过该测试"
                                                    )
                                                )
                                    else
                                        let totalScore = answers |> Array.sumBy (fun item -> item.Score)

                                        match findMatchedLevel definition totalScore with
                                        | None ->
                                            return
                                                NotFoundOrOkOrProblem<_>
                                                    .op_Implicit (
                                                        TypedResults.Problem(
                                                            statusCode = 500,
                                                            title = "result level not configured"
                                                        )
                                                    )
                                        | Some level ->
                                            record.TotalScore <- totalScore
                                            record.ResultLevel <- level.Title
                                            record.ResultTitle <- $"{totalScore}分 | {level.Title}"
                                            record.Result <- level
                                            record.Completed <- true
                                            record.CompletedAt <- Nullable now
                                            record.UpdatedAt <- now
                                            let! _ = db.SaveChangesAsync()

                                            let! _ = Joy.tryAward db userId "Test" testType
                                            let! _ = Analytics.recordActivity db userId

                                            let resultPayload =
                                                {| title = level.Title
                                                   subtitle = level.Subtitle
                                                   innerMonologues = level.InnerMonologues
                                                   analysis = level.Analysis
                                                   actionPlan = level.ActionPlan
                                                   minScore = level.MinScore
                                                   maxScore = level.MaxScore |}

                                            let payload =
                                                {| recordId = record.Id
                                                   points = definition.PointsPerCompletion
                                                   totalScore = totalScore
                                                   resultLevel = level.Title
                                                   result = resultPayload |}

                                            return NotFoundOrOkOrProblem<_>.op_Implicit (TypedResults.Ok(payload))
                    })
        )
        |> ignore

        tests.MapGet(
            "/records",
            Func<ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<Ok<_>>>(fun principal userManager db ->
                task {
                    let userId = userManager.GetUserId principal |> Guid.Parse

                    let! rows =
                        db.TestRecords
                            .AsNoTracking()
                            .Where(fun item -> item.UserId = userId && item.Completed)
                            .OrderByDescending(fun item -> item.CompletedAt)
                            .ToListAsync()

                    let! _ = Analytics.recordActivity db userId

                    return
                        TypedResults.Ok
                            {| items =
                                rows
                                |> Seq.map (fun item ->
                                    {| id = item.Id
                                       testType = item.TestType
                                       totalScore = item.TotalScore
                                       resultLevel = item.ResultLevel
                                       resultTitle = item.ResultTitle
                                       completedAt = item.CompletedAt |})
                                |> Seq.toArray |}

                })
        )
        |> ignore

        tests.MapGet(
            "/records/{id:guid}",
            Func<Guid, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<NotFoundOrOk<_>>>
                (fun id principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse

                        let! row =
                            db.TestRecords.SingleOrDefaultAsync(fun item -> item.Id = id && item.UserId = userId)

                        if isNull row then
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.NotFound())
                        else
                            let! _ = Analytics.recordActivity db userId
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.Ok(toResultPayload row))
                    })
        )
        |> ignore
