namespace Backend

open System
open System.Collections.Generic
open System.Security.Claims
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Channels
open System.Threading.Tasks
open System.Net.ServerSentEvents
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Http.HttpResults
open Microsoft.AspNetCore.Identity
open Microsoft.EntityFrameworkCore
open Microsoft.Extensions.AI
open Microsoft.Extensions.DependencyInjection

module Ai =
    type private UnauthorizedOrSse<'T> = Results<UnauthorizedHttpResult, ServerSentEventsResult<'T>>
    type private NotFoundOrOk<'T> = Results<NotFound, Ok<'T>>

    [<CLIMutable>]
    type GenerateSuggestionsRequest =
        { Location: string
          Latitude: Nullable<float>
          Longitude: Nullable<float> }

    let private describePeriod (hour: int) =
        match hour with
        | h when h < 6 -> "凌晨"
        | h when h < 12 -> "上午"
        | h when h < 18 -> "下午"
        | h when h < 22 -> "晚上"
        | _ -> "深夜"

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

    let private maxSuggestionSlots = 10
    let private maxPersistedReasoningLength = 3900

    let private normalizeSectionText (value: string) =
        if isNull value then
            ""
        else
            value.Replace("\r\n", "\n").Trim()

    let private truncateForPersistence (maxLength: int) (value: string) =
        let normalized = normalizeSectionText value

        if String.IsNullOrEmpty normalized || normalized.Length <= maxLength then
            normalized
        elif maxLength <= 1 then
            normalized.Substring(0, maxLength)
        else
            normalized.Substring(0, maxLength - 1).TrimEnd() + "…"

    let private buildContextJson
        (profile: UserProfileEntity)
        (location: string)
        (period: string)
        (latitude: Nullable<float>)
        (longitude: Nullable<float>)
        =
        JsonSerializer.Serialize
            {| gender = profile.Gender
               birthYear = Db.toOption profile.BirthYear
               profession = profile.Profession
               mbti = profile.Mbti
               zodiac = profile.Zodiac
               chineseZodiac = profile.ChineseZodiac
               location = location
               period = period
               latitude = Db.toOption latitude
               longitude = Db.toOption longitude |}

    let private buildSystemPrompt () =
        $"""
你是“现在爽一下”功能里的建议生成助手。你的任务是基于用户资料，生成 1 条当下就能执行的建议。

要求：
1. 语气要温和、具体、不说教，不要像心理咨询报告。
2. 建议必须轻量、马上能开始，避免空泛鸡汤。
3. 不要重复用户最近保留的建议，也不要只是改写同一句话。
4. 推理过程会由系统单独展示，你不要在最终回答里重复解释为什么，也不要输出额外说明。
5. 最终回答只能是一句中文建议，20 到 60 个字，不能输出 Markdown、编号、JSON、标签、引号或补充说明。
"""

    let private buildUserPrompt
        (profile: UserProfileEntity)
        (location: string)
        (period: string)
        (recentSuggestions: string array)
        =
        let recentText =
            if recentSuggestions.Length = 0 then
                "暂无最近建议"
            else
                recentSuggestions
                |> Array.mapi (fun index item -> $"{index + 1}. {item}")
                |> String.concat "\n"

        $"""
用户名称：{profile.Name}
当前时段：{period}
当前位置：{location}
性别：{if String.IsNullOrWhiteSpace profile.Gender then
        "未填写"
    else
        profile.Gender}
出生年份：{match Db.toOption profile.BirthYear with
      | Some birthYear -> string birthYear
      | None -> "未填写"}
职业：{if String.IsNullOrWhiteSpace profile.Profession then
        "未填写"
    else
        profile.Profession}
MBTI：{if String.IsNullOrWhiteSpace profile.Mbti then
          "未填写"
      else
          profile.Mbti}
星座：{if String.IsNullOrWhiteSpace profile.Zodiac then
        "未填写"
    else
        profile.Zodiac}
生肖：{if String.IsNullOrWhiteSpace profile.ChineseZodiac then
        "未填写"
    else
        profile.ChineseZodiac}

最近保留的建议，禁止重复：
{recentText}
"""

    let private tryGetTextDelta (update: ChatResponseUpdate) =
        let contents = update.Contents

        if isNull contents then
            ""
        else
            contents
            |> Seq.choose (fun content ->
                match content with
                | :? TextContent as text when not (String.IsNullOrWhiteSpace text.Text) -> Some text.Text
                | _ -> None)
            |> String.concat ""

    let private tryGetReasoningDelta (update: ChatResponseUpdate) =
        let contents = update.Contents

        if isNull contents then
            ""
        else
            contents
            |> Seq.choose (fun content ->
                match content with
                | :? TextReasoningContent as reasoning when not (String.IsNullOrWhiteSpace reasoning.Text) ->
                    Some reasoning.Text
                | _ -> None)
            |> String.concat ""

    let private createSseItem (eventType: string) (payload: obj) =
        SseItem<string>(JsonSerializer.Serialize payload, eventType)

    let map (app: WebApplication) =
        let ai = app.MapGroup "/ai" |> EndpointValidation.enableDataAnnotationsValidation
        let metrics = app.Services.GetRequiredService<Observability.BusinessMetrics>()
        ai.RequireAuthorization() |> ignore

        ai.MapPost(
            "/suggestion",
            Func<
                GenerateSuggestionsRequest,
                ClaimsPrincipal,
                UserManager<AppUser>,
                AppDbContext,
                IChatClient,
                HttpContext,
                CancellationToken,
                Task<UnauthorizedOrSse<string>>
             >
                (fun request principal userManager db chatClient httpContext cancellationToken ->
                    task {
                        let! user = userManager.GetUserAsync principal

                        if isNull user then
                            return UnauthorizedOrSse<_>.op_Implicit (TypedResults.Unauthorized())
                        else
                            httpContext.Response.Headers.CacheControl <- "no-cache, no-store"
                            httpContext.Response.Headers["X-Accel-Buffering"] <- "no"

                            let channel =
                                Channel.CreateUnbounded<SseItem<string>>(
                                    UnboundedChannelOptions(SingleReader = true, SingleWriter = true)
                                )

                            let writeEvent (eventType: string) (payload: obj) =
                                channel.Writer.WriteAsync(createSseItem eventType payload, cancellationToken).AsTask()

                            let runStream () =
                                task {
                                    try
                                        try
                                            let! profile = ensureProfile db user
                                            let now = ChinaTime.toBeijing DateTimeOffset.UtcNow
                                            let period = describePeriod now.Hour

                                            let location =
                                                if not (String.IsNullOrWhiteSpace request.Location) then
                                                    request.Location
                                                elif not (String.IsNullOrWhiteSpace profile.Location) then
                                                    profile.Location.Trim()
                                                else
                                                    "你所在的城市"

                                            let retainedQuery =
                                                query {
                                                    for item in db.AiSuggestions do
                                                        where (item.UserId = user.Id)
                                                        sortByDescending item.CreatedAt
                                                        select item
                                                }

                                            let! retainedRows = retainedQuery.ToListAsync cancellationToken
                                            let retainedRows: List<AiSuggestionEntity> = retainedRows

                                            let latest = retainedRows |> Seq.tryHead

                                            let nextSlot =
                                                latest
                                                |> Option.map (fun item -> item.Sequence % maxSuggestionSlots + 1)
                                                |> Option.defaultValue 1

                                            let retainedCount = retainedRows.Count |> min maxSuggestionSlots

                                            let rowToReuse: AiSuggestionEntity option =
                                                retainedRows |> Seq.tryFind (fun item -> item.Sequence = nextSlot)

                                            let recentSuggestions =
                                                retainedRows
                                                |> Seq.sortByDescending (fun item -> item.CreatedAt)
                                                |> Seq.truncate maxSuggestionSlots
                                                |> Seq.map (fun item -> item.Suggestion)
                                                |> Seq.filter (fun item -> not (String.IsNullOrWhiteSpace item))
                                                |> Seq.toArray

                                            let contextJson =
                                                buildContextJson
                                                    profile
                                                    location
                                                    period
                                                    request.Latitude
                                                    request.Longitude

                                            let messages =
                                                [ ChatMessage(ChatRole.System, buildSystemPrompt ())
                                                  ChatMessage(
                                                      ChatRole.User,
                                                      buildUserPrompt profile location period recentSuggestions
                                                  ) ]

                                            let chatOptions =
                                                let options = ChatOptions()
                                                options.ResponseFormat <- ChatResponseFormat.Text

                                                let reasoningOptions = ReasoningOptions()
                                                reasoningOptions.Effort <- ReasoningEffort.Medium
                                                reasoningOptions.Output <- ReasoningOutput.Summary
                                                options.Reasoning <- reasoningOptions
                                                options

                                            let updates =
                                                chatClient.GetStreamingResponseAsync(
                                                    messages,
                                                    chatOptions,
                                                    cancellationToken
                                                )

                                            let enumerator = updates.GetAsyncEnumerator cancellationToken
                                            let suggestionBuilder = StringBuilder()
                                            let reasonBuilder = StringBuilder()
                                            let mutable enumerationError: exn option = None

                                            try
                                                let mutable keepReading = true

                                                while keepReading do
                                                    let! hasNext = enumerator.MoveNextAsync().AsTask()

                                                    if not hasNext then
                                                        keepReading <- false
                                                    else
                                                        let suggestionDelta = tryGetTextDelta enumerator.Current

                                                        if not (String.IsNullOrWhiteSpace suggestionDelta) then
                                                            suggestionBuilder.Append suggestionDelta |> ignore

                                                            do!
                                                                writeEvent
                                                                    "suggestion_delta"
                                                                    {| delta = suggestionDelta |}

                                                        let reasonDelta = tryGetReasoningDelta enumerator.Current

                                                        if not (String.IsNullOrWhiteSpace reasonDelta) then
                                                            reasonBuilder.Append reasonDelta |> ignore

                                                            do! writeEvent "reason_delta" {| delta = reasonDelta |}
                                            with ex ->
                                                enumerationError <- Some ex

                                            let! _ = enumerator.DisposeAsync().AsTask()

                                            match enumerationError with
                                            | Some ex -> raise ex
                                            | None -> ()

                                            let suggestion = suggestionBuilder.ToString() |> normalizeSectionText

                                            let reason =
                                                let actualReason = reasonBuilder.ToString() |> normalizeSectionText

                                                if String.IsNullOrWhiteSpace actualReason then
                                                    $"{profile.Name}，现在是{period}，我先给你一条更容易立刻开始的建议。"
                                                else
                                                    actualReason

                                            let persistedReasoning =
                                                truncateForPersistence maxPersistedReasoningLength reason

                                            if String.IsNullOrWhiteSpace suggestion then
                                                do! writeEvent "error" {| message = "LLM 未返回有效建议。" |}
                                            else
                                                let nowUtc = DateTimeOffset.UtcNow

                                                let entity =
                                                    match rowToReuse with
                                                    | Some existing ->
                                                        existing.BatchId <- Guid.NewGuid()
                                                        existing.Sequence <- nextSlot
                                                        existing.Context <- JsonDocument.Parse contextJson
                                                        existing.Reasoning <- persistedReasoning
                                                        existing.Suggestion <- suggestion
                                                        existing.Reason <- reason
                                                        existing.Accepted <- false
                                                        existing.AcceptedAt <- Nullable()
                                                        existing.CreatedAt <- nowUtc
                                                        existing
                                                    | None ->
                                                        let created =
                                                            AiSuggestionEntity(
                                                                Id = Guid.NewGuid(),
                                                                UserId = user.Id,
                                                                BatchId = Guid.NewGuid(),
                                                                Sequence = nextSlot,
                                                                Context = JsonDocument.Parse contextJson,
                                                                Reasoning = persistedReasoning,
                                                                Suggestion = suggestion,
                                                                Reason = reason,
                                                                Accepted = false,
                                                                CreatedAt = nowUtc
                                                            )

                                                        db.AiSuggestions.Add created |> ignore
                                                        created

                                                let! _ = db.SaveChangesAsync cancellationToken
                                                let! _ = Analytics.recordActivity db user.Id
                                                metrics.RecordAiSuggestion Observability.AiSuggestionAction.Create

                                                do!
                                                    writeEvent
                                                        "complete"
                                                        {| reasoning = reason
                                                           suggestion =
                                                            {| id = entity.Id
                                                               suggestion = entity.Suggestion
                                                               reason = entity.Reason
                                                               slot = entity.Sequence |}
                                                           retainedCount =
                                                            max retainedCount nextSlot |> min maxSuggestionSlots |}
                                        with
                                        | :? OperationCanceledException when cancellationToken.IsCancellationRequested ->
                                            ()
                                        | ex ->
                                            if not cancellationToken.IsCancellationRequested then
                                                do! writeEvent "error" {| message = ex.Message |}
                                    finally
                                        channel.Writer.TryComplete() |> ignore
                                }

                            Task.Run(fun () -> runStream () :> Task) |> ignore

                            return
                                UnauthorizedOrSse<_>
                                    .op_Implicit (
                                        TypedResults.ServerSentEvents(channel.Reader.ReadAllAsync cancellationToken)
                                    )
                    })
        )
        |> ignore

        ai.MapPost(
            "/suggestions/{id:guid}/accept",
            Func<Guid, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<NotFoundOrOk<_>>>
                (fun id principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse

                        let! suggestion =
                            db.AiSuggestions.SingleOrDefaultAsync(fun item -> item.Id = id && item.UserId = userId)

                        if isNull suggestion then
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.NotFound())
                        else
                            suggestion.Accepted <- true
                            suggestion.AcceptedAt <- Nullable DateTimeOffset.UtcNow
                            let! _ = db.SaveChangesAsync()
                            let! _ = Analytics.recordActivity db userId
                            metrics.RecordAiSuggestion Observability.AiSuggestionAction.Accept
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.Ok {| accepted = true |})
                    })
        )
        |> ignore
