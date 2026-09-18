namespace Backend

open System.Collections.Generic
open System.Diagnostics
open System.Diagnostics.Metrics

module Observability =
    [<Literal>]
    let MeterName = "Backend.Business"

    [<Literal>]
    let ActivitySourceName = "Backend.Business"

    let ActivitySource = new ActivitySource(ActivitySourceName)

    [<RequireQualifiedAccess>]
    type MetricResult =
        | Success
        | Failed

        member this.TagValue =
            match this with
            | Success -> "success"
            | Failed -> "failed"

    [<RequireQualifiedAccess>]
    type AuthProvider =
        | Password
        | Wechat
        | RefreshToken

        member this.TagValue =
            match this with
            | Password -> "password"
            | Wechat -> "wechat"
            | RefreshToken -> "refresh_token"

    [<RequireQualifiedAccess>]
    type PostAction =
        | Create
        | Delete
        | View
        | Like
        | Unlike
        | Favorite
        | Unfavorite

        member this.TagValue =
            match this with
            | Create -> "create"
            | Delete -> "delete"
            | View -> "view"
            | Like -> "like"
            | Unlike -> "unlike"
            | Favorite -> "favorite"
            | Unfavorite -> "unfavorite"

    [<RequireQualifiedAccess>]
    type JoyInteractionAction =
        | Tap
        | LongPress

        member this.TagValue =
            match this with
            | Tap -> "tap"
            | LongPress -> "long_press"

    [<RequireQualifiedAccess>]
    type AnalyticsEventType =
        | PageStay
        | ButtonClick

        member this.TagValue =
            match this with
            | PageStay -> "page_stay"
            | ButtonClick -> "button_click"

    [<RequireQualifiedAccess>]
    type AiSuggestionAction =
        | Create
        | Accept

        member this.TagValue =
            match this with
            | Create -> "create"
            | Accept -> "accept"

    [<RequireQualifiedAccess>]
    type ProfileAction =
        | Update

        member this.TagValue =
            match this with
            | Update -> "update"

    [<RequireQualifiedAccess>]
    type CommentAction =
        | Create

        member this.TagValue =
            match this with
            | Create -> "create"

    module private MetricTags =
        [<Literal>]
        let Result = "result"

        [<Literal>]
        let Provider = "provider"

        [<Literal>]
        let Action = "action"

        [<Literal>]
        let EventType = "event_type"

    let private tag key (value: string) = KeyValuePair<string, obj>(key, value)

    let private add1 (counter: Counter<int64>) (firstTag: KeyValuePair<string, obj>) =
        let mutable tags = TagList()
        tags.Add(firstTag.Key, firstTag.Value)
        counter.Add(1L, &tags)

    let private add2
        (counter: Counter<int64>)
        (firstTag: KeyValuePair<string, obj>)
        (secondTag: KeyValuePair<string, obj>)
        =
        let mutable tags = TagList()
        tags.Add(firstTag.Key, firstTag.Value)
        tags.Add(secondTag.Key, secondTag.Value)
        counter.Add(1L, &tags)

    module private CachedTags =
        let resultSuccess = tag MetricTags.Result MetricResult.Success.TagValue
        let resultFailed = tag MetricTags.Result MetricResult.Failed.TagValue

        let providerPassword = tag MetricTags.Provider AuthProvider.Password.TagValue
        let providerWechat = tag MetricTags.Provider AuthProvider.Wechat.TagValue

        let providerRefreshToken =
            tag MetricTags.Provider AuthProvider.RefreshToken.TagValue

        let postCreate = tag MetricTags.Action PostAction.Create.TagValue
        let postDelete = tag MetricTags.Action PostAction.Delete.TagValue
        let postView = tag MetricTags.Action PostAction.View.TagValue
        let postLike = tag MetricTags.Action PostAction.Like.TagValue
        let postUnlike = tag MetricTags.Action PostAction.Unlike.TagValue
        let postFavorite = tag MetricTags.Action PostAction.Favorite.TagValue
        let postUnfavorite = tag MetricTags.Action PostAction.Unfavorite.TagValue

        let joyTap = tag MetricTags.Action JoyInteractionAction.Tap.TagValue
        let joyLongPress = tag MetricTags.Action JoyInteractionAction.LongPress.TagValue

        let analyticsPageStay =
            tag MetricTags.EventType AnalyticsEventType.PageStay.TagValue

        let analyticsButtonClick =
            tag MetricTags.EventType AnalyticsEventType.ButtonClick.TagValue

        let aiSuggestionCreate = tag MetricTags.Action AiSuggestionAction.Create.TagValue
        let aiSuggestionAccept = tag MetricTags.Action AiSuggestionAction.Accept.TagValue

        let profileUpdate = tag MetricTags.Action ProfileAction.Update.TagValue
        let commentCreate = tag MetricTags.Action CommentAction.Create.TagValue

        let resultTag result =
            match result with
            | MetricResult.Success -> resultSuccess
            | MetricResult.Failed -> resultFailed

        let providerTag provider =
            match provider with
            | AuthProvider.Password -> providerPassword
            | AuthProvider.Wechat -> providerWechat
            | AuthProvider.RefreshToken -> providerRefreshToken

        let postActionTag action =
            match action with
            | PostAction.Create -> postCreate
            | PostAction.Delete -> postDelete
            | PostAction.View -> postView
            | PostAction.Like -> postLike
            | PostAction.Unlike -> postUnlike
            | PostAction.Favorite -> postFavorite
            | PostAction.Unfavorite -> postUnfavorite

        let joyActionTag action =
            match action with
            | JoyInteractionAction.Tap -> joyTap
            | JoyInteractionAction.LongPress -> joyLongPress

        let analyticsEventTag eventType =
            match eventType with
            | AnalyticsEventType.PageStay -> analyticsPageStay
            | AnalyticsEventType.ButtonClick -> analyticsButtonClick

        let aiSuggestionActionTag action =
            match action with
            | AiSuggestionAction.Create -> aiSuggestionCreate
            | AiSuggestionAction.Accept -> aiSuggestionAccept

        let profileActionTag action =
            match action with
            | ProfileAction.Update -> profileUpdate

        let commentActionTag action =
            match action with
            | CommentAction.Create -> commentCreate

    type BusinessMetrics(meterFactory: IMeterFactory) =
        let meter = meterFactory.Create MeterName

        let authRegister =
            meter.CreateCounter<int64>(
                name = "backend.auth.register",
                unit = "{operation}",
                description = "Number of registration attempts by result."
            )

        let authLogin =
            meter.CreateCounter<int64>(
                name = "backend.auth.login",
                unit = "{operation}",
                description = "Number of login attempts by provider and result."
            )

        let authRefresh =
            meter.CreateCounter<int64>(
                name = "backend.auth.refresh",
                unit = "{operation}",
                description = "Number of refresh-token exchanges by result."
            )

        let aiSuggestionAction =
            meter.CreateCounter<int64>(
                name = "backend.ai.suggestion.action",
                unit = "{event}",
                description = "Number of AI suggestion actions by action type."
            )

        let profileAction =
            meter.CreateCounter<int64>(
                name = "backend.profile.action",
                unit = "{event}",
                description = "Number of profile actions by action type."
            )

        let commentAction =
            meter.CreateCounter<int64>(
                name = "backend.comment.action",
                unit = "{event}",
                description = "Number of comment actions by action type."
            )

        let joyInteraction =
            meter.CreateCounter<int64>(
                name = "backend.joy.interaction",
                unit = "{event}",
                description = "Number of joy interactions by action."
            )

        let analyticsEvent =
            meter.CreateCounter<int64>(
                name = "backend.analytics.event",
                unit = "{event}",
                description = "Number of analytics events by event type."
            )

        let postAction =
            meter.CreateCounter<int64>(
                name = "backend.post.action",
                unit = "{event}",
                description = "Number of post actions by action type."
            )

        let commentActionCounter = commentAction

        member _.AuthRegister(result: MetricResult) =
            add1 authRegister (CachedTags.resultTag result)

        member _.AuthLogin(result: MetricResult, provider: AuthProvider) =
            add2 authLogin (CachedTags.resultTag result) (CachedTags.providerTag provider)

        member _.AuthRefresh(result: MetricResult) =
            add1 authRefresh (CachedTags.resultTag result)

        member _.RecordAiSuggestion(action: AiSuggestionAction) =
            add1 aiSuggestionAction (CachedTags.aiSuggestionActionTag action)

        member _.RecordProfileAction(action: ProfileAction) =
            add1 profileAction (CachedTags.profileActionTag action)

        member _.JoyInteraction(action: JoyInteractionAction) =
            add1 joyInteraction (CachedTags.joyActionTag action)

        member _.AnalyticsEvent(eventType: AnalyticsEventType) =
            add1 analyticsEvent (CachedTags.analyticsEventTag eventType)

        member _.PostAction(action: PostAction) =
            add1 postAction (CachedTags.postActionTag action)

        member _.RecordCommentAction(action: CommentAction) =
            add1 commentActionCounter (CachedTags.commentActionTag action)
