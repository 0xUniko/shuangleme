namespace Backend

open System
open System.Threading
open System.Text.Json
open Microsoft.AspNetCore.Identity
open Microsoft.AspNetCore.Identity.EntityFrameworkCore
open Microsoft.EntityFrameworkCore
open Npgsql

[<CLIMutable>]
type TestOption =
    { Label: string
      Text: string
      Score: int }

[<CLIMutable>]
type TestQuestion =
    { Id: string
      Order: int
      Text: string
      Options: TestOption array }

[<CLIMutable>]
type ResultActionDay =
    { Day: int
      Title: string
      Description: string }

[<CLIMutable>]
type ResultLevel =
    { MinScore: int
      MaxScore: int
      Title: string
      Subtitle: string
      InnerMonologues: string array
      Analysis: string
      ActionPlan: ResultActionDay array }

[<CLIMutable>]
type TestAnswer =
    { QuestionId: string
      SelectedOption: string
      Score: int }

[<AllowNullLiteral>]
type AppUser() =
    inherit IdentityUser<Guid>()
    member val RegisteredAt = DateTimeOffset.UtcNow with get, set
    member val LastActiveAt = Nullable<DateTimeOffset>() with get, set

[<AllowNullLiteral>]
type UserProfileEntity() =
    member val UserId = Guid.Empty with get, set
    member val Name = "" with get, set
    member val AvatarUrl: string = null with get, set
    member val Gender: string = null with get, set
    member val BirthYear = Nullable<int>() with get, set
    member val Mbti: string = null with get, set
    member val Zodiac: string = null with get, set
    member val ChineseZodiac: string = null with get, set
    member val Profession: string = null with get, set
    member val Location: string = null with get, set
    member val CreatedAt = DateTimeOffset.UtcNow with get, set
    member val UpdatedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type AddressEntity() =
    member val Id = Guid.Empty with get, set
    member val UserId = Guid.Empty with get, set
    member val Name = "" with get, set
    member val Phone = "" with get, set
    member val Province = "" with get, set
    member val City = "" with get, set
    member val District = "" with get, set
    member val Detail = "" with get, set
    member val IsDefault = false with get, set
    member val IsDeleted = false with get, set
    member val DeletedAt = Nullable<DateTimeOffset>() with get, set
    member val CreatedAt = DateTimeOffset.UtcNow with get, set
    member val UpdatedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type PostEntity() =
    member val Id = Guid.Empty with get, set
    member val UserId = Guid.Empty with get, set
    member val Content = "" with get, set
    member val ImagesJson: string array = [||] with get, set
    member val TopicsJson: string array = [||] with get, set
    member val IsFeatured = false with get, set
    member val FeaturedAt = Nullable<DateTimeOffset>() with get, set
    member val ViewCount = 0 with get, set
    member val LikeCount = 0 with get, set
    member val FavoriteCount = 0 with get, set
    member val CommentCount = 0 with get, set
    member val IsDeleted = false with get, set
    member val DeletedAt = Nullable<DateTimeOffset>() with get, set
    member val CreatedAt = DateTimeOffset.UtcNow with get, set
    member val UpdatedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type PostLikeEntity() =
    member val PostId = Guid.Empty with get, set
    member val UserId = Guid.Empty with get, set
    member val CreatedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type PostFavoriteEntity() =
    member val PostId = Guid.Empty with get, set
    member val UserId = Guid.Empty with get, set
    member val CreatedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type CommentEntity() =
    member val Id = Guid.Empty with get, set
    member val PostId = Guid.Empty with get, set
    member val UserId = Guid.Empty with get, set
    member val Content = "" with get, set
    member val IsDeleted = false with get, set
    member val DeletedAt = Nullable<DateTimeOffset>() with get, set
    member val CreatedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type HotTopicEntity() =
    member val Id = Guid.Empty with get, set
    member val Title = "" with get, set
    member val IsActive = true with get, set
    member val SortOrder = 0 with get, set
    member val CreatedBy = Guid.Empty with get, set
    member val IsDeleted = false with get, set
    member val DeletedAt = Nullable<DateTimeOffset>() with get, set
    member val CreatedAt = DateTimeOffset.UtcNow with get, set
    member val UpdatedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type BannerEntity() =
    member val Id = Guid.Empty with get, set
    member val Title = "" with get, set
    member val Subtitle: string = null with get, set
    member val ImageUrl = "" with get, set
    member val LinkType = "page" with get, set
    member val LinkTarget = "" with get, set
    member val SortOrder = 0 with get, set
    member val IsActive = true with get, set
    member val IsDeleted = false with get, set
    member val DeletedAt = Nullable<DateTimeOffset>() with get, set
    member val CreatedAt = DateTimeOffset.UtcNow with get, set
    member val UpdatedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type DailyTaskProgressEntity() =
    member val UserId = Guid.Empty with get, set
    member val TaskType = "" with get, set
    member val ActivityDate = DateOnly.FromDateTime(DateTime.UtcNow) with get, set
    member val Count = 0 with get, set
    member val PointsEarned = 0 with get, set
    member val UpdatedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type AiSuggestionEntity() =
    member val Id = Guid.Empty with get, set
    member val UserId = Guid.Empty with get, set
    member val BatchId = Guid.Empty with get, set
    member val Sequence = 0 with get, set
    member val Context: JsonDocument = null with get, set
    member val Reasoning = "" with get, set
    member val Suggestion = "" with get, set
    member val Reason: string = null with get, set
    member val Accepted = false with get, set
    member val CreatedAt = DateTimeOffset.UtcNow with get, set
    member val AcceptedAt = Nullable<DateTimeOffset>() with get, set

[<AllowNullLiteral>]
type JoyEventEntity() =
    member val Id = Guid.Empty with get, set
    member val UserId = Guid.Empty with get, set
    member val ActionType = "" with get, set
    member val Score = 0 with get, set
    member val Year = 0 with get, set
    member val CreatedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type AnalyticsPageStayEntity() =
    member val Id = Guid.Empty with get, set
    member val UserId = Guid.Empty with get, set
    member val PageName = "" with get, set
    member val DurationMs = 0 with get, set
    member val CreatedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type AnalyticsButtonClickEntity() =
    member val Id = Guid.Empty with get, set
    member val UserId = Guid.Empty with get, set
    member val ButtonKey = "" with get, set
    member val CreatedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type UserDailyActivityEntity() =
    member val UserId = Guid.Empty with get, set
    member val ActivityDate = DateOnly.FromDateTime(DateTime.UtcNow) with get, set
    member val LastActivityAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type TestDefinitionEntity() =
    member val Id = Guid.Empty with get, set
    member val TestType = "" with get, set
    member val Title = "" with get, set
    member val Questions = ResizeArray<TestQuestion>() with get, set
    member val ResultLevels = ResizeArray<ResultLevel>() with get, set
    member val DailyLimit = 1 with get, set
    member val PointsPerCompletion = 5 with get, set
    member val IsActive = true with get, set
    member val IsDeleted = false with get, set
    member val DeletedAt = Nullable<DateTimeOffset>() with get, set
    member val CreatedAt = DateTimeOffset.UtcNow with get, set
    member val UpdatedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type TestRecordEntity() =
    member val Id = Guid.Empty with get, set
    member val UserId = Guid.Empty with get, set
    member val TestId = Guid.Empty with get, set
    member val TestType = "" with get, set
    member val Answers = ResizeArray<TestAnswer>() with get, set
    member val TotalScore = 0 with get, set
    member val ResultLevel = "" with get, set
    member val ResultTitle = "" with get, set
    member val Result: ResultLevel = Unchecked.defaultof<_> with get, set
    member val Completed = false with get, set
    member val StartedAt = DateTimeOffset.UtcNow with get, set
    member val CompletedAt = Nullable<DateTimeOffset>() with get, set
    member val UpdatedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type CounselorEntity() =
    member val Id = Guid.Empty with get, set
    member val Name = "" with get, set
    member val Level = "" with get, set
    member val Specialty = "" with get, set
    member val Bio = "" with get, set
    member val AvatarUrl: string = null with get, set
    member val WechatQr: string = null with get, set
    member val UnlockCost = 0 with get, set
    member val Quote: string = null with get, set
    member val IsActive = true with get, set
    member val SortOrder = 0 with get, set
    member val IsDeleted = false with get, set
    member val DeletedAt = Nullable<DateTimeOffset>() with get, set
    member val CreatedAt = DateTimeOffset.UtcNow with get, set
    member val UpdatedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type CounselorUnlockEntity() =
    member val Id = Guid.Empty with get, set
    member val UserId = Guid.Empty with get, set
    member val CounselorId = Guid.Empty with get, set
    member val Cost = 0 with get, set
    member val UnlockedAt = DateTimeOffset.UtcNow with get, set

[<AllowNullLiteral>]
type InviteCodeEntity() =
    member val Id = Guid.Empty with get, set
    member val Code = "" with get, set
    member val CreatedByUserId = Guid.Empty with get, set
    member val CreatedAt = DateTimeOffset.UtcNow with get, set
    member val UsedByUserId = Nullable<Guid>() with get, set
    member val UsedAt = Nullable<DateTimeOffset>() with get, set

type AppDbContext(options: DbContextOptions<AppDbContext>) =
    inherit IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)

    member this.UserProfiles = this.Set<UserProfileEntity>()
    member this.Addresses = this.Set<AddressEntity>()
    member this.Posts = this.Set<PostEntity>()
    member this.PostLikes = this.Set<PostLikeEntity>()
    member this.PostFavorites = this.Set<PostFavoriteEntity>()
    member this.Comments = this.Set<CommentEntity>()
    member this.HotTopics = this.Set<HotTopicEntity>()
    member this.Banners = this.Set<BannerEntity>()
    member this.DailyTaskProgress = this.Set<DailyTaskProgressEntity>()
    member this.AiSuggestions = this.Set<AiSuggestionEntity>()
    member this.JoyEvents = this.Set<JoyEventEntity>()
    member this.AnalyticsPageStays = this.Set<AnalyticsPageStayEntity>()
    member this.AnalyticsButtonClicks = this.Set<AnalyticsButtonClickEntity>()
    member this.UserDailyActivities = this.Set<UserDailyActivityEntity>()
    member this.TestDefinitions = this.Set<TestDefinitionEntity>()
    member this.TestRecords = this.Set<TestRecordEntity>()
    member this.Counselors = this.Set<CounselorEntity>()
    member this.CounselorUnlocks = this.Set<CounselorUnlockEntity>()
    member this.InviteCodes = this.Set<InviteCodeEntity>()

    member private this.ApplySoftDeleteRules() =
        let now = DateTimeOffset.UtcNow

        for entry in this.ChangeTracker.Entries() do
            if entry.State = EntityState.Deleted then
                let isDeletedProperty = entry.Metadata.FindProperty("IsDeleted")
                let deletedAtProperty = entry.Metadata.FindProperty("DeletedAt")

                if not (isNull isDeletedProperty) && not (isNull deletedAtProperty) then
                    entry.State <- EntityState.Modified
                    entry.CurrentValues["IsDeleted"] <- box true
                    entry.CurrentValues["DeletedAt"] <- box (Nullable now)

                    let updatedAtProperty = entry.Metadata.FindProperty("UpdatedAt")

                    if not (isNull updatedAtProperty) then
                        entry.CurrentValues["UpdatedAt"] <- box now

    override this.SaveChanges(acceptAllChangesOnSuccess: bool) =
        this.ApplySoftDeleteRules()
        base.SaveChanges(acceptAllChangesOnSuccess)

    override this.SaveChangesAsync(acceptAllChangesOnSuccess: bool, cancellationToken: CancellationToken) =
        this.ApplySoftDeleteRules()
        base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken)

    override _.OnModelCreating(modelBuilder: ModelBuilder) =
        base.OnModelCreating modelBuilder

        let users = modelBuilder.Entity<AppUser>()
        users.HasIndex("RegisteredAt") |> ignore
        users.HasIndex("LastActiveAt") |> ignore

        let profiles = modelBuilder.Entity<UserProfileEntity>()
        profiles.HasKey "UserId" |> ignore
        profiles.Property(fun x -> x.Name).HasMaxLength(100) |> ignore
        profiles.Property(fun x -> x.AvatarUrl).HasMaxLength(400) |> ignore
        profiles.Property(fun x -> x.Gender).HasMaxLength(30) |> ignore
        profiles.Property(fun x -> x.Mbti).HasMaxLength(10) |> ignore
        profiles.Property(fun x -> x.Zodiac).HasMaxLength(30) |> ignore
        profiles.Property(fun x -> x.ChineseZodiac).HasMaxLength(60) |> ignore
        profiles.Property(fun x -> x.Profession).HasMaxLength(100) |> ignore
        profiles.Property(fun x -> x.Location).HasMaxLength(120) |> ignore

        let addresses = modelBuilder.Entity<AddressEntity>()
        addresses.HasKey("Id") |> ignore
        addresses.Property(fun x -> x.Id).ValueGeneratedOnAdd() |> ignore
        addresses.HasQueryFilter(fun x -> not x.IsDeleted) |> ignore
        addresses.HasIndex("UserId", "UpdatedAt") |> ignore
        addresses.Property(fun x -> x.Name).HasMaxLength(80) |> ignore
        addresses.Property(fun x -> x.Phone).HasMaxLength(30) |> ignore
        addresses.Property(fun x -> x.Province).HasMaxLength(60) |> ignore
        addresses.Property(fun x -> x.City).HasMaxLength(60) |> ignore
        addresses.Property(fun x -> x.District).HasMaxLength(60) |> ignore
        addresses.Property(fun x -> x.Detail).HasMaxLength(200) |> ignore

        let posts = modelBuilder.Entity<PostEntity>()
        posts.HasKey("Id") |> ignore
        posts.Property(fun x -> x.Id).ValueGeneratedOnAdd() |> ignore
        posts.HasQueryFilter(fun x -> not x.IsDeleted) |> ignore
        posts.HasIndex("UserId", "CreatedAt") |> ignore
        posts.HasIndex("IsFeatured", "CreatedAt") |> ignore
        posts.Property(fun x -> x.Content).HasMaxLength(500) |> ignore
        posts.Property(fun x -> x.ImagesJson).HasColumnType("text[]") |> ignore
        posts.Property(fun x -> x.TopicsJson).HasColumnType("text[]") |> ignore

        let likes = modelBuilder.Entity<PostLikeEntity>()
        likes.HasKey("PostId", "UserId") |> ignore
        likes.HasIndex("UserId", "CreatedAt") |> ignore

        let favorites = modelBuilder.Entity<PostFavoriteEntity>()
        favorites.HasKey("PostId", "UserId") |> ignore
        favorites.HasIndex("UserId", "CreatedAt") |> ignore

        let comments = modelBuilder.Entity<CommentEntity>()
        comments.HasKey("Id") |> ignore
        comments.Property(fun x -> x.Id).ValueGeneratedOnAdd() |> ignore
        comments.HasQueryFilter(fun x -> not x.IsDeleted) |> ignore
        comments.HasIndex("PostId", "CreatedAt") |> ignore
        comments.HasIndex("UserId", "CreatedAt") |> ignore
        comments.Property(fun x -> x.Content).HasMaxLength(300) |> ignore

        let topics = modelBuilder.Entity<HotTopicEntity>()
        topics.HasKey("Id") |> ignore
        topics.Property(fun x -> x.Id).ValueGeneratedOnAdd() |> ignore
        topics.HasQueryFilter(fun x -> not x.IsDeleted) |> ignore
        topics.Property(fun x -> x.Title).HasMaxLength(120) |> ignore
        topics.HasIndex("IsActive", "SortOrder") |> ignore

        let banners = modelBuilder.Entity<BannerEntity>()
        banners.HasKey("Id") |> ignore
        banners.Property(fun x -> x.Id).ValueGeneratedOnAdd() |> ignore
        banners.HasQueryFilter(fun x -> not x.IsDeleted) |> ignore
        banners.Property(fun x -> x.Title).HasMaxLength(120) |> ignore
        banners.Property(fun x -> x.Subtitle).HasMaxLength(200) |> ignore
        banners.Property(fun x -> x.ImageUrl).HasMaxLength(400) |> ignore
        banners.Property(fun x -> x.LinkType).HasMaxLength(20) |> ignore
        banners.Property(fun x -> x.LinkTarget).HasMaxLength(400) |> ignore
        banners.HasIndex("IsActive", "SortOrder") |> ignore

        let taskProgress = modelBuilder.Entity<DailyTaskProgressEntity>()
        taskProgress.HasKey("UserId", "TaskType", "ActivityDate") |> ignore
        taskProgress.Property(fun x -> x.TaskType).HasMaxLength(30) |> ignore
        taskProgress.Property(fun x -> x.ActivityDate).HasColumnType("date") |> ignore
        taskProgress.HasIndex("ActivityDate") |> ignore

        let ai = modelBuilder.Entity<AiSuggestionEntity>()
        ai.HasKey("Id") |> ignore
        ai.Property(fun x -> x.Id).ValueGeneratedOnAdd() |> ignore
        ai.HasIndex("UserId", "CreatedAt") |> ignore
        ai.HasIndex("BatchId", "Sequence") |> ignore
        ai.Property(fun x -> x.Context).HasColumnType("jsonb") |> ignore
        ai.Property(fun x -> x.Reasoning).HasMaxLength(4000) |> ignore

        let joy = modelBuilder.Entity<JoyEventEntity>()
        joy.HasKey("Id") |> ignore
        joy.Property(fun x -> x.Id).ValueGeneratedOnAdd() |> ignore
        joy.Property(fun x -> x.ActionType).HasMaxLength(30) |> ignore
        joy.HasIndex("UserId", "CreatedAt") |> ignore
        joy.HasIndex("Year", "CreatedAt") |> ignore

        let pageStay = modelBuilder.Entity<AnalyticsPageStayEntity>()
        pageStay.HasKey("Id") |> ignore
        pageStay.Property(fun x -> x.Id).ValueGeneratedOnAdd() |> ignore
        pageStay.Property(fun x -> x.PageName).HasMaxLength(80) |> ignore
        pageStay.HasIndex("PageName", "CreatedAt") |> ignore
        pageStay.HasIndex("UserId", "CreatedAt") |> ignore

        let buttonClick = modelBuilder.Entity<AnalyticsButtonClickEntity>()
        buttonClick.HasKey("Id") |> ignore
        buttonClick.Property(fun x -> x.Id).ValueGeneratedOnAdd() |> ignore
        buttonClick.Property(fun x -> x.ButtonKey).HasMaxLength(80) |> ignore
        buttonClick.HasIndex("ButtonKey", "CreatedAt") |> ignore
        buttonClick.HasIndex("UserId", "CreatedAt") |> ignore

        let activity = modelBuilder.Entity<UserDailyActivityEntity>()
        activity.HasKey("UserId", "ActivityDate") |> ignore
        activity.Property(fun x -> x.ActivityDate).HasColumnType("date") |> ignore
        activity.HasIndex("ActivityDate") |> ignore

        let testDefinitions = modelBuilder.Entity<TestDefinitionEntity>()
        testDefinitions.HasKey("Id") |> ignore
        testDefinitions.Property(fun x -> x.Id).ValueGeneratedOnAdd() |> ignore
        testDefinitions.HasQueryFilter(fun x -> not x.IsDeleted) |> ignore
        testDefinitions.Property(fun x -> x.TestType).HasMaxLength(30) |> ignore
        testDefinitions.Property(fun x -> x.Title).HasMaxLength(120) |> ignore

        testDefinitions.Property(fun x -> x.Questions).HasColumnType("jsonb").HasColumnName("questions_json")
        |> ignore

        testDefinitions.Property(fun x -> x.ResultLevels).HasColumnType("jsonb").HasColumnName("result_levels_json")
        |> ignore

        testDefinitions.HasIndex("TestType").HasFilter("is_deleted = FALSE").IsUnique()
        |> ignore

        testDefinitions.HasIndex("IsActive", "UpdatedAt") |> ignore

        let testRecords = modelBuilder.Entity<TestRecordEntity>()
        testRecords.HasKey("Id") |> ignore
        testRecords.Property(fun x -> x.Id).ValueGeneratedOnAdd() |> ignore
        testRecords.Property(fun x -> x.TestType).HasMaxLength(30) |> ignore
        testRecords.Property(fun x -> x.ResultLevel).HasMaxLength(80) |> ignore
        testRecords.Property(fun x -> x.ResultTitle).HasMaxLength(120) |> ignore

        testRecords.Property(fun x -> x.Answers).HasColumnType("jsonb").HasColumnName("answers_json")
        |> ignore

        testRecords.Property(fun x -> x.Result).HasColumnType("jsonb").HasColumnName("result_json")
        |> ignore

        testRecords.HasIndex("UserId", "TestType", "StartedAt") |> ignore
        testRecords.HasIndex("UserId", "CompletedAt") |> ignore

        let counselors = modelBuilder.Entity<CounselorEntity>()
        counselors.HasKey("Id") |> ignore
        counselors.Property(fun x -> x.Id).ValueGeneratedOnAdd() |> ignore
        counselors.HasQueryFilter(fun x -> not x.IsDeleted) |> ignore
        counselors.Property(fun x -> x.Name).HasMaxLength(80) |> ignore
        counselors.Property(fun x -> x.Level).HasMaxLength(20) |> ignore
        counselors.Property(fun x -> x.Specialty).HasMaxLength(120) |> ignore
        counselors.Property(fun x -> x.AvatarUrl).HasMaxLength(400) |> ignore
        counselors.Property(fun x -> x.WechatQr).HasMaxLength(400) |> ignore
        counselors.Property(fun x -> x.Quote).HasMaxLength(300) |> ignore
        counselors.Property(fun x -> x.Bio).HasMaxLength(4000) |> ignore
        counselors.HasIndex("IsActive", "SortOrder") |> ignore

        let counselorUnlocks = modelBuilder.Entity<CounselorUnlockEntity>()
        counselorUnlocks.HasKey("Id") |> ignore
        counselorUnlocks.Property(fun x -> x.Id).ValueGeneratedOnAdd() |> ignore
        counselorUnlocks.HasIndex("UserId", "CounselorId").IsUnique() |> ignore
        counselorUnlocks.HasIndex("UserId", "UnlockedAt") |> ignore

        let invites = modelBuilder.Entity<InviteCodeEntity>()
        invites.HasKey("Id") |> ignore
        invites.Property(fun x -> x.Id).ValueGeneratedOnAdd() |> ignore
        invites.HasIndex("Code").IsUnique() |> ignore
        invites.HasIndex("CreatedByUserId", "CreatedAt") |> ignore
        invites.Property(fun x -> x.Code).HasMaxLength(64) |> ignore
        invites.Property(fun x -> x.UsedAt).IsConcurrencyToken() |> ignore

module Db =
    let toOption (value: Nullable<'T>) =
        if value.HasValue then Some value.Value else None

    let toNullable value =
        match value with
        | Some item -> Nullable(item)
        | None -> Nullable()

    let rec private findPostgresException (ex: exn) =
        match ex with
        | :? PostgresException as postgres -> Some postgres
        | _ when not (isNull ex.InnerException) -> findPostgresException ex.InnerException
        | _ -> None

    let isUniqueViolation (ex: exn) =
        match findPostgresException ex with
        | Some postgres when postgres.SqlState = PostgresErrorCodes.UniqueViolation -> true
        | _ -> false
