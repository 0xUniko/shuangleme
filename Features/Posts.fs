namespace Backend

open System
open System.Collections.Generic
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

module Posts =
    type private NotFoundOrOk<'T> = Results<NotFound, Ok<'T>>
    type private NotFoundOrCreated<'T> = Results<NotFound, Created<'T>>
    type private NotFoundOrForbiddenOrOk<'T> = Results<NotFound, StatusCodeHttpResult, Ok<'T>>

    [<Literal>]
    let private MaxPostImageCount = 9

    [<Literal>]
    let private MaxPostTopicLength = CommunityTopics.MaxTopicLength

    [<CLIMutable>]
    type CreatePostRequest =
        { [<MaxLength(500)>]
          Content: string
          Images: string array
          Topics: string array
          [<MaxLength(MaxPostTopicLength)>]
          Topic: string }

        interface IValidatableObject with
            member this.Validate _ =
                seq {
                    if isNull this.Images then
                        yield ValidationResult("images is required", [ nameof this.Images ])
                    elif this.Images.Length > MaxPostImageCount then
                        yield ValidationResult($"images count must be <= {MaxPostImageCount}", [ nameof this.Images ])

                    if
                        String.IsNullOrWhiteSpace this.Content
                        && (isNull this.Images || this.Images.Length = 0)
                    then
                        yield ValidationResult("content or images is required", [ nameof this.Content ])

                    if isNull this.Topics then
                        yield ValidationResult("topics is required", [ nameof this.Topics ])
                    elif this.Topics |> Array.exists String.IsNullOrWhiteSpace then
                        yield ValidationResult("topics must not contain empty items", [ nameof this.Topics ])
                    elif this.Topics |> Array.exists (fun topic -> topic.Length > MaxPostTopicLength) then
                        yield ValidationResult($"topic length must be <= {MaxPostTopicLength}", [ nameof this.Topics ])

                    if not (isNull this.Topic) && String.IsNullOrWhiteSpace this.Topic then
                        yield ValidationResult("topic must not be empty", [ nameof this.Topic ])
                    elif not (isNull this.Topic) && this.Topic.Length > MaxPostTopicLength then
                        yield ValidationResult($"topic length must be <= {MaxPostTopicLength}", [ nameof this.Topic ])
                }

    [<CLIMutable>]
    type CreateCommentRequest =
        { [<Required>]
          [<MaxLength(300)>]
          Content: string }

    [<CLIMutable>]
    type UpdateFeaturedRequest = { Featured: bool }

    let private defaultTopics = [| "不结婚的生活有多爽？"; "最近一次让你突然觉得值了的瞬间"; "男人怎么把日子过得更通透" |]

    let private ensureDefaultTopics (db: AppDbContext) =
        task {
            let! anyTopics = db.HotTopics.IgnoreQueryFilters().AnyAsync()

            if not anyTopics then
                let now = DateTimeOffset.UtcNow

                defaultTopics
                |> Array.mapi (fun index title ->
                    HotTopicEntity(Title = title, IsActive = true, SortOrder = index, CreatedAt = now, UpdatedAt = now))
                |> db.HotTopics.AddRange

                let! _ = db.SaveChangesAsync()
                ()
        }

    let private isTopicBoundary (content: string) (index: int) =
        index < 0 || index >= content.Length || Char.IsWhiteSpace content[index]

    let private extractTopicsFromContent (content: string) =
        if String.IsNullOrWhiteSpace content then
            [||]
        else
            let topics = ResizeArray<string>()
            let seen = HashSet<string> StringComparer.Ordinal

            let rec scan index =
                if index >= content.Length then
                    ()
                elif content[index] <> '#' then
                    scan (index + 1)
                elif not (isTopicBoundary content (index - 1)) then
                    scan (index + 1)
                else
                    let startIndex = index + 1

                    if startIndex >= content.Length || isTopicBoundary content startIndex then
                        scan (index + 1)
                    else
                        let mutable endIndex = startIndex

                        while endIndex < content.Length && not (isTopicBoundary content endIndex) do
                            endIndex <- endIndex + 1

                        let topic = content.Substring(startIndex, endIndex - startIndex)

                        if String.IsNullOrWhiteSpace topic || topic.Length > MaxPostTopicLength then
                            scan (index + 1)
                        else
                            if seen.Add topic then
                                topics.Add topic

                            scan endIndex

            scan 0
            topics.ToArray()

    let private collectPostTopics (content: string) (requestTopics: string array) (legacyTopic: string) =
        let collected = ResizeArray<string>()
        let seen = HashSet<string> StringComparer.Ordinal

        let appendTopic (topic: string) =
            if not (isNull topic) && seen.Add topic then
                collected.Add topic

        extractTopicsFromContent content |> Array.iter appendTopic

        requestTopics |> Array.iter appendTopic

        appendTopic legacyTopic
        collected.ToArray()

    let private findPostById (db: AppDbContext) (postId: Guid) =
        db.Posts.SingleOrDefaultAsync(fun item -> item.Id = postId)

    let private softDeleteCommentsByPostId (db: AppDbContext) (postId: Guid) =
        task {
            let! comments = db.Comments.Where(fun item -> item.PostId = postId).ToListAsync()

            if comments.Count > 0 then
                db.Comments.RemoveRange comments
        }

    let private toCommentPayload (authorNames: Map<Guid, string>) (item: CommentEntity) =
        {| id = item.Id
           author =
            {| userId = item.UserId
               nickname = authorNames |> Map.tryFind item.UserId |> Option.defaultValue "匿名用户" |}
           content = item.Content
           createdAt = item.CreatedAt |}

    let private toPostPayload
        (currentUserId: Guid)
        (authorMap: Dictionary<Guid, UserProfileEntity>)
        (likedSet: Set<Guid>)
        (commentsMap: Map<Guid, obj array>)
        (item: PostEntity)
        =
        let authorProfile =
            match authorMap.TryGetValue item.UserId with
            | true, value -> value
            | _ -> null

        {| id = item.Id
           author =
            {| userId = item.UserId
               nickname =
                if isNull authorProfile || String.IsNullOrWhiteSpace authorProfile.Name then
                    "匿名用户"
                else
                    authorProfile.Name
               avatar =
                if isNull authorProfile || String.IsNullOrWhiteSpace authorProfile.AvatarUrl then
                    null
                else
                    authorProfile.AvatarUrl |}
           content = item.Content
           images = if isNull item.ImagesJson then [||] else item.ImagesJson
           topics = if isNull item.TopicsJson then [||] else item.TopicsJson
           topic =
            if isNull item.TopicsJson then
                null
            else
                item.TopicsJson |> Array.tryHead |> Option.toObj
           likeCount = item.LikeCount
           commentCount = item.CommentCount
           favoriteCount = item.FavoriteCount
           viewCount = item.ViewCount
           isFeatured = item.IsFeatured
           liked = likedSet.Contains item.Id
           canDelete = item.UserId = currentUserId
           commentsPreview = commentsMap |> Map.tryFind item.Id |> Option.defaultValue [||]
           createdAt = item.CreatedAt |}

    let map (app: WebApplication) =
        let posts =
            app.MapGroup "/posts" |> EndpointValidation.enableDataAnnotationsValidation

        let topics =
            app.MapGroup "/topics" |> EndpointValidation.enableDataAnnotationsValidation

        let metrics = app.Services.GetRequiredService<Observability.BusinessMetrics>()

        use scope = app.Services.CreateScope()
        let db = scope.ServiceProvider.GetRequiredService<AppDbContext>()
        ensureDefaultTopics db |> fun work -> work.GetAwaiter().GetResult()

        posts.RequireAuthorization() |> ignore
        topics.RequireAuthorization() |> ignore

        topics.MapGet(
            "",
            Func<AppDbContext, ClaimsPrincipal, UserManager<AppUser>, Task<Ok<_>>>(fun db principal userManager ->
                task {
                    let userId = userManager.GetUserId principal |> Guid.Parse

                    let! rows =
                        db.HotTopics
                            .AsNoTracking()
                            .Where(fun item -> item.IsActive)
                            .OrderBy(fun item -> item.SortOrder)
                            .ThenByDescending(fun item -> item.CreatedAt)
                            .ToListAsync()

                    let! _ = Analytics.recordActivity db userId

                    return
                        TypedResults.Ok
                            {| items =
                                rows
                                |> Seq.map (fun item ->
                                    {| id = item.Id
                                       title = item.Title
                                       sortOrder = item.SortOrder |})
                                |> Seq.toArray |}

                })
        )
        |> ignore

        posts.MapPost(
            "",
            Func<CreatePostRequest, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<Created<_>>>
                (fun request principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse
                        let now = DateTimeOffset.UtcNow

                        let topics = collectPostTopics request.Content request.Topics request.Topic

                        let post =
                            PostEntity(
                                UserId = userId,
                                Content = request.Content,
                                ImagesJson = request.Images,
                                TopicsJson = topics,
                                IsFeatured = false,
                                CreatedAt = now,
                                UpdatedAt = now
                            )

                        db.Posts.Add post |> ignore
                        let! _ = db.SaveChangesAsync()
                        let! _ = Joy.tryAward db userId "Post" "created"
                        let! _ = Analytics.recordActivity db userId
                        metrics.PostAction Observability.PostAction.Create

                        return TypedResults.Created($"/posts/{post.Id}", {| id = post.Id |})
                    })
        )
        |> ignore

        posts.MapGet(
            "",
            Func<
                Pagination.CursorQuery,
                string,
                string,
                ClaimsPrincipal,
                UserManager<AppUser>,
                AppDbContext,
                Task<Ok<_>>
             >
                (fun pagination filter topic principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse
                        let limit = pagination.ResolvedLimit
                        let cursor = pagination.ResolvedCursor

                        let baseQuery =
                            match filter with
                            | "all" -> db.Posts.AsNoTracking()
                            | "mine" -> db.Posts.AsNoTracking().Where(fun item -> item.UserId = userId)
                            | "featured" -> db.Posts.AsNoTracking().Where(fun item -> item.IsFeatured)
                            | _ -> invalidArg (nameof filter) $"Unsupported post filter: {filter}"

                        let topicQuery =
                            if isNull topic then
                                baseQuery
                            else
                                baseQuery.Where(fun item -> item.TopicsJson.Contains topic)

                        let query =
                            Pagination.applyCursorFilter topicQuery cursor (fun item -> item.CreatedAt) (fun item ->
                                item.Id)

                        let! rows =
                            query
                                .OrderByDescending(fun item -> item.IsFeatured)
                                .ThenByDescending(fun item -> item.CreatedAt)
                                .ThenByDescending(fun item -> item.Id)
                                .Take(limit + 1)
                                .ToListAsync()

                        let hasMore, pageItems = Pagination.paginate limit rows
                        let postIds = pageItems |> Array.map (fun item -> item.Id)
                        let authorIds = pageItems |> Array.map (fun item -> item.UserId) |> Array.distinct

                        let! authorMap =
                            db.UserProfiles
                                .AsNoTracking()
                                .Where(fun item -> authorIds.Contains item.UserId)
                                .ToDictionaryAsync((fun item -> item.UserId), (fun item -> item))

                        let! likedPostIds =
                            db.PostLikes
                                .AsNoTracking()
                                .Where(fun item -> item.UserId = userId && postIds.Contains item.PostId)
                                .Select(fun item -> item.PostId)
                                .ToListAsync()

                        let! commentRows =
                            db.Comments
                                .AsNoTracking()
                                .Where(fun item -> postIds.Contains item.PostId)
                                .OrderByDescending(fun item -> item.CreatedAt)
                                .ToListAsync()

                        let commentAuthorIds =
                            commentRows |> Seq.map (fun item -> item.UserId) |> Seq.distinct |> Seq.toArray

                        let! commentAuthorRows =
                            db.UserProfiles
                                .AsNoTracking()
                                .Where(fun item -> commentAuthorIds.Contains item.UserId)
                                .ToListAsync()

                        let commentAuthorMap =
                            commentAuthorRows |> Seq.map (fun item -> item.UserId, item.Name) |> Map.ofSeq

                        let commentsMap =
                            commentRows
                            |> Seq.groupBy (fun item -> item.PostId)
                            |> Seq.map (fun (postId, rows) ->
                                let preview =
                                    rows
                                    |> Seq.truncate 2
                                    |> Seq.rev
                                    |> Seq.map (toCommentPayload commentAuthorMap >> box)
                                    |> Seq.toArray

                                postId, preview)
                            |> Map.ofSeq

                        let likedSet = likedPostIds |> Seq.toList |> Set.ofList

                        let nextCursor =
                            Pagination.buildNextCursor hasMore pageItems (fun item -> item.CreatedAt) (fun item ->
                                item.Id)

                        let! _ = Analytics.recordActivity db userId

                        return
                            TypedResults.Ok
                                {| items = pageItems |> Array.map (toPostPayload userId authorMap likedSet commentsMap)
                                   nextCursor = nextCursor |}

                    })
        )
        |> ignore

        posts.MapDelete(
            "/{id:guid}",
            Func<Guid, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<NotFoundOrForbiddenOrOk<_>>>
                (fun id principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse
                        let! post = findPostById db id

                        if isNull post then
                            return NotFoundOrForbiddenOrOk<_>.op_Implicit (TypedResults.NotFound())
                        elif post.UserId <> userId then
                            return
                                NotFoundOrForbiddenOrOk<_>
                                    .op_Implicit (TypedResults.StatusCode StatusCodes.Status403Forbidden)
                        else
                            let! _ = db.PostLikes.Where(fun item -> item.PostId = id).ExecuteDeleteAsync()
                            let! _ = db.PostFavorites.Where(fun item -> item.PostId = id).ExecuteDeleteAsync()
                            do! softDeleteCommentsByPostId db id
                            db.Posts.Remove post |> ignore
                            let! _ = db.SaveChangesAsync()
                            let! _ = Analytics.recordActivity db userId
                            metrics.PostAction Observability.PostAction.Delete
                            return NotFoundOrForbiddenOrOk<_>.op_Implicit (TypedResults.Ok {| deleted = true |})
                    })
        )
        |> ignore

        posts.MapPost(
            "/{id:guid}/view",
            Func<Guid, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<NotFoundOrOk<_>>>
                (fun id principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse
                        let! post = findPostById db id

                        if isNull post then
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.NotFound())
                        else
                            post.ViewCount <- post.ViewCount + 1
                            let! _ = db.SaveChangesAsync()
                            let! _ = Analytics.recordActivity db userId
                            metrics.PostAction Observability.PostAction.View
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.Ok {| viewCount = post.ViewCount |})
                    })
        )
        |> ignore

        posts.MapPost(
            "/{id:guid}/like",
            Func<Guid, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<NotFoundOrOk<_>>>
                (fun id principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse
                        let! post = findPostById db id

                        if isNull post then
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.NotFound())
                        else
                            let! existing =
                                db.PostLikes
                                    .AsNoTracking()
                                    .SingleOrDefaultAsync(fun item -> item.PostId = id && item.UserId = userId)

                            if not (isNull existing) then
                                return
                                    NotFoundOrOk<_>
                                        .op_Implicit (
                                            TypedResults.Ok
                                                {| liked = true
                                                   likeCount = post.LikeCount |}

                                        )
                            else
                                db.PostLikes.Add(
                                    PostLikeEntity(PostId = id, UserId = userId, CreatedAt = DateTimeOffset.UtcNow)
                                )
                                |> ignore

                                post.LikeCount <- post.LikeCount + 1
                                let! _ = db.SaveChangesAsync()

                                if post.UserId <> userId then
                                    let! _ = Joy.tryAward db post.UserId "Post" "liked"

                                    ()

                                let! _ = Analytics.recordActivity db userId
                                metrics.PostAction Observability.PostAction.Like

                                return
                                    NotFoundOrOk<_>
                                        .op_Implicit (
                                            TypedResults.Ok
                                                {| liked = true
                                                   likeCount = post.LikeCount |}

                                        )
                    })
        )
        |> ignore

        posts.MapDelete(
            "/{id:guid}/like",
            Func<Guid, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<NotFoundOrOk<_>>>
                (fun id principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse
                        let! post = findPostById db id

                        if isNull post then
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.NotFound())
                        else
                            let! existing =
                                db.PostLikes.SingleOrDefaultAsync(fun item -> item.PostId = id && item.UserId = userId)

                            if not (isNull existing) then
                                db.PostLikes.Remove existing |> ignore
                                post.LikeCount <- max 0 (post.LikeCount - 1)
                                let! _ = db.SaveChangesAsync()
                                metrics.PostAction Observability.PostAction.Unlike

                            let! _ = Analytics.recordActivity db userId

                            return
                                NotFoundOrOk<_>
                                    .op_Implicit (
                                        TypedResults.Ok
                                            {| liked = false
                                               likeCount = post.LikeCount |}

                                    )
                    })
        )
        |> ignore

        posts.MapPost(
            "/{id:guid}/comments",
            Func<
                Guid,
                CreateCommentRequest,
                ClaimsPrincipal,
                UserManager<AppUser>,
                AppDbContext,
                Task<NotFoundOrCreated<_>>
             >
                (fun id request principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse
                        let! post = findPostById db id

                        if isNull post then
                            return NotFoundOrCreated<_>.op_Implicit (TypedResults.NotFound())
                        else
                            let comment =
                                CommentEntity(
                                    PostId = id,
                                    UserId = userId,
                                    Content = request.Content,
                                    CreatedAt = DateTimeOffset.UtcNow
                                )

                            db.Comments.Add comment |> ignore
                            post.CommentCount <- post.CommentCount + 1
                            let! _ = db.SaveChangesAsync()

                            if post.UserId <> userId then
                                let! _ = Joy.tryAward db post.UserId "Post" "commented"

                                ()

                            let! _ = Analytics.recordActivity db userId
                            metrics.RecordCommentAction Observability.CommentAction.Create

                            return
                                NotFoundOrCreated<_>
                                    .op_Implicit (
                                        TypedResults.Created(
                                            $"/posts/{id}/comments/{comment.Id}",
                                            {| id = comment.Id |}
                                        )
                                    )
                    })
        )
        |> ignore

        posts.MapGet(
            "/{id:guid}/comments",
            Func<
                Guid,
                Pagination.CursorQuery,
                ClaimsPrincipal,
                UserManager<AppUser>,
                AppDbContext,
                Task<NotFoundOrOk<_>>
             >
                (fun id pagination principal userManager db ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse
                        let limit = pagination.ResolvedLimit
                        let cursor = pagination.ResolvedCursor

                        let! post = findPostById db id

                        if isNull post then
                            return NotFoundOrOk<_>.op_Implicit (TypedResults.NotFound())
                        else
                            let query =
                                Pagination.applyCursorFilter
                                    (db.Comments.AsNoTracking().Where(fun item -> item.PostId = id))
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

                            let authorIds = pageItems |> Array.map (fun item -> item.UserId) |> Array.distinct

                            let! authorRows =
                                db.UserProfiles
                                    .AsNoTracking()
                                    .Where(fun item -> authorIds.Contains item.UserId)
                                    .ToListAsync()

                            let authorMap =
                                authorRows |> Seq.map (fun item -> item.UserId, item.Name) |> Map.ofSeq

                            let nextCursor =
                                Pagination.buildNextCursor hasMore pageItems (fun item -> item.CreatedAt) (fun item ->
                                    item.Id)

                            let! _ = Analytics.recordActivity db userId

                            return
                                NotFoundOrOk<_>
                                    .op_Implicit (
                                        TypedResults.Ok
                                            {| items = pageItems |> Array.map (toCommentPayload authorMap)
                                               nextCursor = nextCursor |}

                                    )
                    })
        )
        |> ignore
