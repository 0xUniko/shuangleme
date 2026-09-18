namespace Backend

open System
open System.Linq
open System.Net
open System.Security.Claims
open System.Text
open System.Text.Encodings.Web
open System.Text.Json
open System.Threading.Tasks
open Microsoft.AspNetCore.Antiforgery
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Identity
open Microsoft.EntityFrameworkCore
open Microsoft.Extensions.DependencyInjection

module AdminPortal =
    type private ContentHttpResult = HttpResults.ContentHttpResult
    type private RedirectHttpResult = HttpResults.RedirectHttpResult

    type private ContentOrRedirect =
        HttpResults.Results<
            ContentHttpResult,
            RedirectHttpResult
        >

    let private htmlEncode (value: string) =
        if isNull value then "" else WebUtility.HtmlEncode value

    let private layout (title: string) (body: string) =
        """
<!DOCTYPE html>
<html lang="zh-CN">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>__TITLE__</title>
  <style>
    body { font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif; margin: 0; background: #f4f6f8; color: #1f2937; }
    .wrap { max-width: 1100px; margin: 20px auto; padding: 0 16px 24px; }
    .card { background: #fff; border-radius: 10px; padding: 16px; margin-bottom: 14px; box-shadow: 0 1px 3px rgba(0,0,0,0.06); }
    h1, h2, h3 { margin: 0 0 12px; }
    .nav { display: flex; gap: 8px; flex-wrap: wrap; margin-bottom: 12px; }
    .nav a, .btn { display: inline-block; padding: 8px 12px; border-radius: 8px; border: 1px solid #d1d5db; text-decoration: none; color: #111827; background: #fff; cursor: pointer; }
    .btn-primary { background: #98e240; border-color: #7bc42f; }
    .btn-danger { color: #991b1b; border-color: #fecaca; background: #fef2f2; }
    table { width: 100%; border-collapse: collapse; }
    th, td { border-bottom: 1px solid #e5e7eb; padding: 8px; text-align: left; font-size: 14px; vertical-align: top; }
    input, textarea, select { width: 100%; box-sizing: border-box; padding: 8px; border: 1px solid #d1d5db; border-radius: 8px; font-size: 14px; }
    textarea { min-height: 80px; }
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(180px, 1fr)); gap: 10px; }
    .metric { background: #f9fafb; border: 1px solid #e5e7eb; border-radius: 8px; padding: 10px; }
    .metric .k { font-size: 12px; color: #6b7280; }
    .metric .v { font-size: 20px; font-weight: 700; margin-top: 4px; }
    .inline { display: inline-flex; gap: 8px; align-items: center; }
    .error { color: #b91c1c; margin-bottom: 12px; }
    .notice { border-radius: 8px; padding: 10px 12px; margin-bottom: 12px; font-size: 14px; }
    .notice-error { background: #fef2f2; color: #991b1b; border: 1px solid #fecaca; }
    .notice-success { background: #f0fdf4; color: #166534; border: 1px solid #bbf7d0; }
    .hint { font-size: 13px; color: #6b7280; line-height: 1.6; }
    .json-box { min-height: 220px; font-family: Consolas, "Courier New", monospace; }
        .post-images { display: flex; flex-wrap: wrap; gap: 8px; max-width: 320px; }
        .post-thumb { width: 72px; height: 72px; border-radius: 8px; overflow: hidden; border: 1px solid #e5e7eb; background: #f9fafb; flex: 0 0 auto; }
        .post-thumb img { width: 100%; height: 100%; object-fit: cover; display: block; }
        .post-image-count { font-size: 12px; color: #6b7280; margin-top: 6px; }
        .toolbar { display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: 10px; margin: 12px 0 16px; }
        .toolbar-actions { display: flex; gap: 8px; align-items: end; }
        .ops-stack { display: flex; flex-wrap: wrap; gap: 8px; }
        .badge { display: inline-block; padding: 3px 8px; border-radius: 999px; font-size: 12px; font-weight: 600; }
        .badge-muted { background: #f3f4f6; color: #4b5563; }
        .badge-danger { background: #fef2f2; color: #991b1b; }
        .badge-success { background: #f0fdf4; color: #166534; }
        .meta-list { display: grid; gap: 4px; }
        .admin-image-stack { display: grid; gap: 10px; }
        .admin-image-card { border: 1px solid #e5e7eb; border-radius: 10px; padding: 10px; background: #f9fafb; }
        .admin-image-label { font-size: 13px; font-weight: 600; margin-bottom: 8px; }
        .admin-image-preview { width: 120px; height: 120px; object-fit: cover; display: block; border-radius: 10px; border: 1px solid #d1d5db; background: #fff; }
        .admin-image-link { display: inline-block; }
  </style>
</head>
<body>
  <div class="wrap">
    __BODY__
  </div>
</body>
</html>
"""
        |> fun template -> template.Replace("__TITLE__", htmlEncode title).Replace("__BODY__", body)

    let private createAntiforgeryInput (httpContext: HttpContext) =
        let antiforgery = httpContext.RequestServices.GetRequiredService<IAntiforgery>()
        let tokens = antiforgery.GetAndStoreTokens httpContext

        let requestToken =
            if isNull tokens.RequestToken then
                ""
            else
                tokens.RequestToken

        $"<input type=\"hidden\" name=\"{htmlEncode tokens.FormFieldName}\" value=\"{htmlEncode requestToken}\" />"

    let private adminNav (basePath: PathString) (antiforgeryInput: string) =
        let dashboardPath = basePath
        let usersPath = basePath.Add(PathString "/users")
        let postsPath = basePath.Add(PathString "/posts")
        let topicsPath = basePath.Add(PathString "/topics")
        let counselorsPath = basePath.Add(PathString "/counselors")
        let questionsPath = basePath.Add(PathString "/questions")
        let logoutPath = basePath.Add(PathString "/logout")

        $"""
<div class="nav">
  <a href="{dashboardPath}">统计看板</a>
  <a href="{usersPath}">用户管理</a>
    <a href="{postsPath}">帖子管理</a>
    <a href="{topicsPath}">热议话题</a>
    <a href="{counselorsPath}">咨询师管理</a>
  <a href="{questionsPath}">测试配置</a>
  <form method="post" action="{logoutPath}" style="display:inline;">
    {antiforgeryInput}
    <button class="btn" type="submit">退出登录</button>
  </form>
</div>
"""

    let private renderLoginPage (basePath: PathString) (errorMessage: string) (antiforgeryInput: string) =
        let loginPath = basePath.Add(PathString "/login")

        let errorHtml =
            if String.IsNullOrWhiteSpace errorMessage then
                ""
            else
                $"<div class=\"error\">{htmlEncode errorMessage}</div>"

        layout
            "运营后台登录"
            $"""
<div class="card" style="max-width:420px;margin:50px auto;">
  <h2>运营后台登录</h2>
  {errorHtml}
    <form method="post" action="{loginPath}">
    {antiforgeryInput}
    <div style="margin-bottom:10px;">
      <label>用户名</label>
      <input name="username" autocomplete="username" />
    </div>
    <div style="margin-bottom:10px;">
      <label>密码</label>
      <input type="password" name="password" autocomplete="current-password" />
    </div>
    <button class="btn btn-primary" type="submit">登录</button>
  </form>
</div>
"""

    let private renderUnauthorizedPage () =
        layout "无权限" "<div class=\"card\"><h3>当前账号没有后台权限</h3><p>请联系管理员分配权限。</p></div>"

    let private renderDashboard
        (basePath: PathString)
        (onlineUsers: int)
        (totalUsers: int)
        (newUsersToday: int)
        (nextDayRetention: string)
        (sevenDayRetention: string)
        (dau: int)
        (uv: int)
        (pv: int)
        (joyClicks: int)
        (highMomentClicks: int)
        (joyNowClicks: int)
        (testClicks: int)
        (postViewTotal: int)
        (postLikeTotal: int)
        (postCommentTotal: int)
        (postFavoriteTotal: int)
        (antiforgeryInput: string)
        =
        layout
            "运营后台"
            $"""
{adminNav basePath antiforgeryInput}
<div class="card">
  <h2>数据统计</h2>
  <div class="grid">
    <div class="metric"><div class="k">当前在线用户数</div><div class="v">{onlineUsers}</div></div>
    <div class="metric"><div class="k">总用户数</div><div class="v">{totalUsers}</div></div>
    <div class="metric"><div class="k">新增用户（日）</div><div class="v">{newUsersToday}</div></div>
    <div class="metric"><div class="k">次日留存</div><div class="v">{nextDayRetention}</div></div>
    <div class="metric"><div class="k">7日留存</div><div class="v">{sevenDayRetention}</div></div>
    <div class="metric"><div class="k">DAU</div><div class="v">{dau}</div></div>
    <div class="metric"><div class="k">UV</div><div class="v">{uv}</div></div>
    <div class="metric"><div class="k">PV</div><div class="v">{pv}</div></div>
  </div>
</div>
<div class="card">
  <h3>按钮总点击</h3>
  <div class="grid">
    <div class="metric"><div class="k">爽按钮</div><div class="v">{joyClicks}</div></div>
    <div class="metric"><div class="k">高爽时刻</div><div class="v">{highMomentClicks}</div></div>
    <div class="metric"><div class="k">爽一下</div><div class="v">{joyNowClicks}</div></div>
    <div class="metric"><div class="k">测测爽度</div><div class="v">{testClicks}</div></div>
  </div>
</div>
<div class="card">
  <h3>帖子指标总量</h3>
  <div class="grid">
    <div class="metric"><div class="k">浏览量</div><div class="v">{postViewTotal}</div></div>
    <div class="metric"><div class="k">点赞数</div><div class="v">{postLikeTotal}</div></div>
    <div class="metric"><div class="k">评论数</div><div class="v">{postCommentTotal}</div></div>
    <div class="metric"><div class="k">收藏量</div><div class="v">{postFavoriteTotal}</div></div>
  </div>
</div>
"""

    let private percentage (numerator: int) (denominator: int) =
        if denominator <= 0 then
            "0.00%"
        else
            let value = (float numerator / float denominator) * 100.0
            value.ToString("0.00") + "%"

    let private toDateRange (dayOffset: int) =
        let start =
            DateTimeOffset(DateTime.UtcNow.Date.AddDays(float dayOffset), TimeSpan.Zero)

        let ending = start.AddDays 1.0
        start, ending

    let private countOnlineUsers (db: AppDbContext) (onlineThreshold: DateTimeOffset) =
        db.Database
            .SqlQuery<int>(
                $"SELECT COUNT(*)::int AS \"Value\" FROM \"AspNetUsers\" WHERE last_active_at >= {onlineThreshold}"
            )
            .SingleAsync()

    let private getDashboardStats (db: AppDbContext) =
        task {
            let now = DateTimeOffset.UtcNow
            let today = DateOnly.FromDateTime now.UtcDateTime
            let onlineThreshold = now.AddMinutes -5.0

            let! onlineUsers = countOnlineUsers db onlineThreshold

            let! totalUsers = db.Users.CountAsync()

            let todayStart, todayEnd = toDateRange 0

            let! newUsersToday =
                db.Users.CountAsync(fun user -> user.RegisteredAt >= todayStart && user.RegisteredAt < todayEnd)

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

            let! postViewTotal = db.Posts.Select(fun item -> item.ViewCount).SumAsync()
            let! postLikeTotal = db.Posts.Select(fun item -> item.LikeCount).SumAsync()
            let! postCommentTotal = db.Posts.Select(fun item -> item.CommentCount).SumAsync()
            let! postFavoriteTotal = db.Posts.Select(fun item -> item.FavoriteCount).SumAsync()

            return
                {| onlineUsers = onlineUsers
                   totalUsers = totalUsers
                   newUsersToday = newUsersToday
                   nextDayRetention = percentage nextDayRetained nextDayCohortCount
                   sevenDayRetention = percentage sevenDayRetained sevenDayCohortCount
                   dau = dau
                   uv = uv
                   pv = pv
                   joyClicks = joyClicks
                   highMomentClicks = highMomentClicks
                   joyNowClicks = joyNowClicks
                   testClicks = testClicks
                   postViewTotal = postViewTotal
                   postLikeTotal = postLikeTotal
                   postCommentTotal = postCommentTotal
                   postFavoriteTotal = postFavoriteTotal |}
        }

    let private renderUsersPage (basePath: PathString) (usersHtml: string) (antiforgeryInput: string) =
        layout
            "用户管理"
            $"""
{adminNav basePath antiforgeryInput}
<div class="card">
    <h2>用户管理与权限分配</h2>
    <table>
        <thead>
            <tr>
                <th>用户ID</th>
                <th>用户名</th>
                <th>角色</th>
                <th>操作</th>
            </tr>
        </thead>
        <tbody>
            {usersHtml}
        </tbody>
    </table>
</div>
"""

    let private renderPostsPage
        (basePath: PathString)
        (noticeHtml: string)
        (filtersHtml: string)
        (rowsHtml: string)
        (antiforgeryInput: string)
        =
        layout
            "帖子管理"
            $"""
{adminNav basePath antiforgeryInput}
<div class="card">
    <h2>帖子管理</h2>
    {noticeHtml}
    <p class="hint">支持按作者、精华状态、是否含图和删除状态筛选。删帖会进入后台回收站，可在已删除视图中恢复。</p>
    {filtersHtml}
    <table>
        <thead>
            <tr>
                <th>帖子ID</th>
                <th>作者</th>
                <th>内容</th>
                <th>发布时间</th>
                <th>是否已删除</th>
                <th>点赞 / 评论</th>
                <th>图片</th>
                <th>管理操作</th>
            </tr>
        </thead>
        <tbody>
            {rowsHtml}
        </tbody>
    </table>
</div>
"""

    let private renderTopicsPage
        (basePath: PathString)
        (noticeHtml: string)
        (createFormHtml: string)
        (rowsHtml: string)
        (antiforgeryInput: string)
        =
        layout
            "热议话题"
            $"""
{adminNav basePath antiforgeryInput}
<div class="card">
    <h2>新增热议话题</h2>
    {noticeHtml}
    <p class="hint">小程序围观页顶部会展示启用中的热议话题，点击后按同名话题筛选帖子。话题名称会与帖子里的 <code>#话题</code> 匹配，因此不能包含空格，长度上限 {CommunityTopics.MaxTopicLength} 个字符。</p>
    {createFormHtml}
</div>
<div class="card">
    <h2>热议话题列表</h2>
    <table>
        <thead>
            <tr>
                <th>话题</th>
                <th>排序</th>
                <th>是否启用</th>
                <th>更新时间</th>
                <th>操作</th>
            </tr>
        </thead>
        <tbody>
            {rowsHtml}
        </tbody>
    </table>
</div>
"""

    let private renderCounselorsPage
        (basePath: PathString)
        (noticeHtml: string)
        (createFormHtml: string)
        (rowsHtml: string)
        (antiforgeryInput: string)
        =
        layout
            "咨询师管理"
            $"""
{adminNav basePath antiforgeryInput}
<div class="card">
    <h2>新增咨询师</h2>
    {noticeHtml}
    <p class="hint">这里直接上传咨询师头像和微信二维码图片，后台会自动保存并在列表中预览，不再手填图片 URL。</p>
    {createFormHtml}
</div>
<div class="card">
    <h2>咨询师列表</h2>
    <table>
        <thead>
            <tr>
                <th>基础信息</th>
                <th>展示内容</th>
                <th>图片与积分</th>
                <th>状态</th>
                <th>操作</th>
            </tr>
        </thead>
        <tbody>
            {rowsHtml}
        </tbody>
    </table>
</div>
"""

    let private jsonOptions =
        let options = JsonSerializerOptions()
        options.PropertyNamingPolicy <- JsonNamingPolicy.CamelCase
        options.PropertyNameCaseInsensitive <- true
        options.WriteIndented <- true
        options.Encoder <- JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        options

    let private tryParseJson<'T> (value: string) =
        try
            Ok(JsonSerializer.Deserialize<'T>(value, jsonOptions))
        with ex ->
            Error ex.Message

    let private validateHotTopicTitle (title: string) =
        if String.IsNullOrWhiteSpace title then
            Error "热议话题不能为空"
        elif title.Length > CommunityTopics.MaxTopicLength then
            Error $"热议话题最多 {CommunityTopics.MaxTopicLength} 个字符"
        elif title.Contains('#') then
            Error "热议话题不要包含 #，系统会自动按话题名匹配"
        elif title |> Seq.exists Char.IsWhiteSpace then
            Error "热议话题不能包含空格"
        else
            Ok title

    let private selectedIf (currentValue: string) (optionValue: string) =
        if String.Equals(currentValue, optionValue, StringComparison.OrdinalIgnoreCase) then
            "selected"
        else
            ""

    let private formatDateTime (value: DateTimeOffset) =
        value.LocalDateTime.ToString "yyyy-MM-dd HH:mm"

    let private formatNullableDateTime (value: Nullable<DateTimeOffset>) =
        if value.HasValue then formatDateTime value.Value else "-"

    let private renderPostImages (images: string array) =
        let normalizedImages =
            if isNull images then
                [||]
            else
                images |> Array.filter (String.IsNullOrWhiteSpace >> not)

        if normalizedImages.Length = 0 then
            "<span class=\"hint\">无图片</span>"
        else
            let thumbs =
                normalizedImages
                |> Array.truncate 4
                |> Array.map (fun imageUrl ->
                    let encodedUrl = htmlEncode imageUrl
                    $"<a class=\"post-thumb\" href=\"{encodedUrl}\" target=\"_blank\" rel=\"noreferrer noopener\"><img src=\"{encodedUrl}\" alt=\"帖子图片\" loading=\"lazy\" /></a>")
                |> String.concat ""

            let countHtml =
                if normalizedImages.Length > 4 then
                    $"<div class=\"post-image-count\">共 {normalizedImages.Length} 张，仅预览前 4 张</div>"
                else
                    $"<div class=\"post-image-count\">共 {normalizedImages.Length} 张</div>"

            $"<div class=\"post-images\">{thumbs}</div>{countHtml}"

    let private renderAdminImagePreview (label: string) (imageUrl: string) =
        let previewHtml =
            if String.IsNullOrWhiteSpace imageUrl then
                "<div class=\"hint\">未上传</div>"
            else
                let encodedUrl = htmlEncode imageUrl
                $"<a class=\"admin-image-link\" href=\"{encodedUrl}\" target=\"_blank\" rel=\"noreferrer noopener\"><img class=\"admin-image-preview\" src=\"{encodedUrl}\" alt=\"{htmlEncode label}\" loading=\"lazy\" /></a>"

        $"<div class=\"admin-image-card\"><div class=\"admin-image-label\">{htmlEncode label}</div>{previewHtml}</div>"

    let private isChecked (value: string) =
        String.Equals(value, "true", StringComparison.OrdinalIgnoreCase)

    let private tryGetUploadedImageUrl
        (httpContext: HttpContext)
        (principal: ClaimsPrincipal)
        (userManager: UserManager<AppUser>)
        (imageStorage: Storage.IImageStorage)
        (file: IFormFile)
        =
        task {
            if isNull file || file.Length <= 0L then
                return None
            else
                let userId = userManager.GetUserId principal |> Guid.Parse
                let! imageUrl = imageStorage.UploadImageAsync(userId, file, httpContext.RequestAborted)
                return Some imageUrl
        }

    let private toPrettyJson<'T> (value: 'T) =
        JsonSerializer.Serialize(value, jsonOptions)

    let private validateTestDefinition
        (testType: string)
        (title: string)
        (questions: TestQuestion array)
        (levels: ResultLevel array)
        =
        if String.IsNullOrWhiteSpace testType then
            Error "测试类型不能为空"
        elif testType <> TestTypes.Joy && testType <> TestTypes.Unpleasant then
            Error "测试类型只支持 joy 和 unpleasant"
        elif String.IsNullOrWhiteSpace title then
            Error "测试标题不能为空"
        elif questions.Length = 0 then
            Error "至少需要配置 1 道题目"
        elif
            questions
            |> Array.exists (fun item -> String.IsNullOrWhiteSpace item.Id || item.Options.Length = 0)
        then
            Error "题目 JSON 缺少必要字段"
        elif levels.Length = 0 then
            Error "至少需要配置 1 个结果分层"
        else
            Ok()

    let private validateCounselorDefinition
        (name: string)
        (level: string)
        (specialty: string)
        (bio: string)
        (avatarUrl: string)
        (wechatQr: string)
        (quote: string)
        (unlockCost: int)
        =
        if String.IsNullOrWhiteSpace name then
            Error "咨询师姓名不能为空"
        elif name.Length > 80 then
            Error "咨询师姓名最多 80 个字符"
        elif String.IsNullOrWhiteSpace level then
            Error "咨询师级别不能为空"
        elif level.Length > 20 then
            Error "咨询师级别最多 20 个字符"
        elif String.IsNullOrWhiteSpace specialty then
            Error "咨询师擅长方向不能为空"
        elif specialty.Length > 120 then
            Error "咨询师擅长方向最多 120 个字符"
        elif String.IsNullOrWhiteSpace bio then
            Error "咨询师简介不能为空"
        elif bio.Length > 4000 then
            Error "咨询师简介最多 4000 个字符"
        elif not (String.IsNullOrWhiteSpace quote) && quote.Length > 300 then
            Error "咨询寄语最多 300 个字符"
        elif unlockCost < 0 then
            Error "解锁积分不能小于 0"
        else
            Ok()

    let private renderQuestionsPage
        (basePath: PathString)
        (noticeHtml: string)
        (createFormHtml: string)
        (rowsHtml: string)
        (antiforgeryInput: string)
        =
        layout
            "测试配置"
            $"""
{adminNav basePath antiforgeryInput}
<div class="card">
  <h2>新增测试</h2>
  {noticeHtml}
  <p class="hint">测试题和结果分层都从这里配置。`TestBank` 不再使用写死示例题，线上实际内容以这里保存的 `test_definitions` 为准。</p>
  {createFormHtml}
</div>
<div class="card">
  <h2>测试配置（增删改）</h2>
  <table>
    <thead>
      <tr>
        <th>测试类型</th>
        <th>标题 / 配置</th>
        <th>题目(JSON 数组)</th>
        <th>结果分层(JSON 数组)</th>
        <th>是否启用</th>
        <th>操作</th>
      </tr>
    </thead>
    <tbody>
      {rowsHtml}
    </tbody>
  </table>
</div>
"""

    let private mapCounselorsAdmin
        (basePath: PathString)
        (counselorsPath: PathString)
        (adminOps: Microsoft.AspNetCore.Routing.RouteGroupBuilder)
        =
        adminOps.MapGet(
            "/counselors",
            Func<HttpContext, AppDbContext, Task<ContentHttpResult>>(fun httpContext db ->
                task {
                    let! rows =
                        db.Counselors
                            .AsNoTracking()
                            .OrderBy(fun item -> item.SortOrder)
                            .ThenByDescending(fun item -> item.CreatedAt)
                            .Take(300)
                            .ToListAsync()

                    let antiforgeryInput = createAntiforgeryInput httpContext
                    let errorMessage = httpContext.Request.Query["error"].ToString().Trim()
                    let successMessage = httpContext.Request.Query["success"].ToString().Trim()

                    let noticeHtml =
                        if not (String.IsNullOrWhiteSpace errorMessage) then
                            $"<div class=\"notice notice-error\">{htmlEncode errorMessage}</div>"
                        elif not (String.IsNullOrWhiteSpace successMessage) then
                            $"<div class=\"notice notice-success\">{htmlEncode successMessage}</div>"
                        else
                            ""

                    let nextSortOrder =
                        rows |> Seq.map (fun item -> item.SortOrder) |> Seq.fold max -1 |> (+) 1

                    let createPath = counselorsPath.Add(PathString "/create")

                    let createFormHtml =
                        $"""
<form method="post" action="{createPath}" enctype="multipart/form-data">
    {antiforgeryInput}
    <div class="grid">
        <div>
            <label>姓名</label>
            <input name="name" placeholder="例如：Kevin" maxlength="80" />
        </div>
        <div>
            <label>级别</label>
            <input name="level" placeholder="例如：高级" maxlength="20" />
        </div>
        <div>
            <label>擅长方向</label>
            <input name="specialty" placeholder="例如：两性情感 / 自我成长" maxlength="120" />
        </div>
        <div>
            <label>解锁积分</label>
            <input name="unlockCost" type="number" value="0" min="0" />
        </div>
        <div>
            <label>排序</label>
            <input name="sortOrder" type="number" value="{nextSortOrder}" />
        </div>
    </div>
    <div style="margin-top:10px;">
        <label>头像图片</label>
        <input name="avatarImage" type="file" accept="image/*" />
    </div>
    <div style="margin-top:10px;">
        <label>微信二维码图片</label>
        <input name="wechatQrImage" type="file" accept="image/*" />
    </div>
    <div style="margin-top:10px;">
        <label>咨询寄语</label>
        <textarea name="quote" maxlength="300" placeholder="一句展示在列表里的短句"></textarea>
    </div>
    <div style="margin-top:10px;">
        <label>简介</label>
        <textarea name="bio" maxlength="4000" placeholder="介绍咨询风格、适合人群等"></textarea>
    </div>
    <div style="margin-top:10px;" class="inline">
        <label class="inline"><input type="checkbox" name="isActive" value="true" checked /> 启用</label>
        <button class="btn btn-primary" type="submit">新增咨询师</button>
    </div>
</form>
"""

                    let rowBuilder = StringBuilder()

                    for row in rows do
                        let updatePath = counselorsPath.Add(PathString $"/{row.Id}/update")
                        let deletePath = counselorsPath.Add(PathString $"/{row.Id}/delete")
                        let checkedAttr = if row.IsActive then "checked" else ""
                        let statusBadgeClass = if row.IsActive then "badge-success" else "badge-muted"
                        let statusLabel = if row.IsActive then "已启用" else "未启用"

                        rowBuilder.Append(
                            $"""
<tr>
    <td>
        <div style="margin-bottom:8px;">
            <label>姓名</label>
            <input name="name" form="update-counselor-{row.Id}" value="{htmlEncode row.Name}" maxlength="80" />
        </div>
        <div style="margin-bottom:8px;">
            <label>级别</label>
            <input name="level" form="update-counselor-{row.Id}" value="{htmlEncode row.Level}" maxlength="20" />
        </div>
        <div>
            <label>擅长方向</label>
            <input name="specialty" form="update-counselor-{row.Id}" value="{htmlEncode row.Specialty}" maxlength="120" />
        </div>
    </td>
    <td>
        <div style="margin-bottom:8px;">
            <label>咨询寄语</label>
            <textarea name="quote" form="update-counselor-{row.Id}" maxlength="300">{htmlEncode row.Quote}</textarea>
        </div>
        <div>
            <label>简介</label>
            <textarea name="bio" form="update-counselor-{row.Id}" maxlength="4000">{htmlEncode row.Bio}</textarea>
        </div>
    </td>
    <td>
        <div class="admin-image-stack" style="margin-bottom:8px;">
            {renderAdminImagePreview "头像" row.AvatarUrl}
            {renderAdminImagePreview "微信二维码" row.WechatQr}
        </div>
        <div style="margin-bottom:8px;">
            <label>更换头像图片</label>
            <input name="avatarImage" type="file" accept="image/*" form="update-counselor-{row.Id}" />
        </div>
        <div style="margin-bottom:8px;">
            <label>更换微信二维码图片</label>
            <input name="wechatQrImage" type="file" accept="image/*" form="update-counselor-{row.Id}" />
        </div>
        <div class="meta-list" style="margin-bottom:8px;">
            <label class="inline"><input type="checkbox" name="clearAvatar" value="true" form="update-counselor-{row.Id}" /> 清空头像</label>
            <label class="inline"><input type="checkbox" name="clearWechatQr" value="true" form="update-counselor-{row.Id}" /> 清空二维码</label>
        </div>
        <div class="grid">
            <div>
                <label>解锁积分</label>
                <input name="unlockCost" type="number" min="0" form="update-counselor-{row.Id}" value="{row.UnlockCost}" />
            </div>
            <div>
                <label>排序</label>
                <input name="sortOrder" type="number" form="update-counselor-{row.Id}" value="{row.SortOrder}" />
            </div>
        </div>
    </td>
    <td>
        <div class="meta-list">
            <div><span class="badge {statusBadgeClass}">{statusLabel}</span></div>
            <div>更新时间：{formatDateTime row.UpdatedAt}</div>
        </div>
    </td>
    <td>
        <form id="update-counselor-{row.Id}" method="post" action="{updatePath}" enctype="multipart/form-data">
            {antiforgeryInput}
            <label class="inline"><input type="checkbox" name="isActive" value="true" {checkedAttr} /> 启用</label>
            <div class="ops-stack" style="margin-top:10px;">
                <button class="btn" type="submit">保存</button>
            </div>
        </form>
        <form method="post" action="{deletePath}" class="inline" style="margin-top:8px;" onsubmit="return confirm('确认删除这个咨询师吗？');">
            {antiforgeryInput}
            <button class="btn btn-danger" type="submit">删除</button>
        </form>
    </td>
</tr>
"""
                        )
                        |> ignore

                    return
                        TypedResults.Content(
                            renderCounselorsPage
                                basePath
                                noticeHtml
                                createFormHtml
                                (rowBuilder.ToString())
                                antiforgeryInput,
                            "text/html; charset=utf-8"
                        )
                })
        )
        |> ignore

        adminOps.MapPost(
            "/counselors/create",
            Func<HttpContext, ClaimsPrincipal, UserManager<AppUser>, Storage.IImageStorage, AppDbContext, Task<RedirectHttpResult>>
                (fun httpContext principal userManager imageStorage db ->
                    task {
                        let! form = httpContext.Request.ReadFormAsync()
                        let name = form["name"].ToString()
                        let level = form["level"].ToString()
                        let specialty = form["specialty"].ToString()
                        let bio = form["bio"].ToString()
                        let quote = form["quote"].ToString()
                        let unlockCost = Int32.Parse(form["unlockCost"].ToString())
                        let sortOrder = Int32.Parse(form["sortOrder"].ToString())
                        let avatarFile = form.Files.GetFile "avatarImage"
                        let wechatQrFile = form.Files.GetFile "wechatQrImage"

                        let isActive = isChecked (form["isActive"].ToString())

                        match validateCounselorDefinition name level specialty bio null null quote unlockCost with
                        | Error message ->
                            return
                                TypedResults.Redirect(
                                    counselorsPath.ToString()
                                    + QueryString($"?error={Uri.EscapeDataString message}").ToString()
                                )
                        | Ok() ->
                            try
                                let! avatarUrl =
                                    tryGetUploadedImageUrl httpContext principal userManager imageStorage avatarFile

                                let! wechatQr =
                                    tryGetUploadedImageUrl httpContext principal userManager imageStorage wechatQrFile

                                let now = DateTimeOffset.UtcNow

                                db.Counselors.Add(
                                    CounselorEntity(
                                        Name = name,
                                        Level = level,
                                        Specialty = specialty,
                                        Bio = bio,
                                        AvatarUrl = Option.toObj avatarUrl,
                                        WechatQr = Option.toObj wechatQr,
                                        UnlockCost = unlockCost,
                                        Quote = quote,
                                        SortOrder = sortOrder,
                                        IsActive = isActive,
                                        CreatedAt = now,
                                        UpdatedAt = now
                                    )
                                )
                                |> ignore

                                let! _ = db.SaveChangesAsync()

                                return
                                    TypedResults.Redirect(
                                        counselorsPath.ToString()
                                        + QueryString(
                                            "?success=%E5%92%A8%E8%AF%A2%E5%B8%88%E5%B7%B2%E6%96%B0%E5%A2%9E"
                                        )
                                            .ToString()
                                    )
                            with
                            | :? ArgumentException as ex ->
                                return
                                    TypedResults.Redirect(
                                        counselorsPath.ToString()
                                        + QueryString($"?error={Uri.EscapeDataString ex.Message}").ToString()
                                    )
                            | _ ->
                                return
                                    TypedResults.Redirect(
                                        counselorsPath.ToString()
                                        + QueryString(
                                            "?error=%E5%9B%BE%E7%89%87%E4%B8%8A%E4%BC%A0%E5%A4%B1%E8%B4%A5%EF%BC%8C%E8%AF%B7%E7%A8%8D%E5%90%8E%E9%87%8D%E8%AF%95"
                                        )
                                            .ToString()
                                    )
                    })
        )
        |> ignore

        adminOps.MapPost(
            "/counselors/{id:guid}/update",
            Func<
                HttpContext,
                Guid,
                ClaimsPrincipal,
                UserManager<AppUser>,
                Storage.IImageStorage,
                AppDbContext,
                Task<RedirectHttpResult>
             >
                (fun httpContext id principal userManager imageStorage db ->
                    task {
                        let! row = db.Counselors.SingleOrDefaultAsync(fun item -> item.Id = id)

                        if isNull row then
                            return
                                TypedResults.Redirect(
                                    counselorsPath.ToString()
                                    + QueryString("?error=%E5%92%A8%E8%AF%A2%E5%B8%88%E4%B8%8D%E5%AD%98%E5%9C%A8")
                                        .ToString()
                                )
                        else
                            let! form = httpContext.Request.ReadFormAsync()
                            let name = form["name"].ToString()
                            let level = form["level"].ToString()
                            let specialty = form["specialty"].ToString()
                            let bio = form["bio"].ToString()
                            let quote = form["quote"].ToString()
                            let unlockCost = Int32.Parse(form["unlockCost"].ToString())
                            let sortOrder = Int32.Parse(form["sortOrder"].ToString())
                            let avatarFile = form.Files.GetFile "avatarImage"
                            let wechatQrFile = form.Files.GetFile "wechatQrImage"
                            let clearAvatar = isChecked (form["clearAvatar"].ToString())
                            let clearWechatQr = isChecked (form["clearWechatQr"].ToString())

                            let isActive = isChecked (form["isActive"].ToString())

                            match
                                validateCounselorDefinition
                                    name
                                    level
                                    specialty
                                    bio
                                    row.AvatarUrl
                                    row.WechatQr
                                    quote
                                    unlockCost
                            with
                            | Error message ->
                                return
                                    TypedResults.Redirect(
                                        counselorsPath.ToString()
                                        + QueryString($"?error={Uri.EscapeDataString message}").ToString()
                                    )
                            | Ok() ->
                                try
                                    let! avatarUrl =
                                        tryGetUploadedImageUrl
                                            httpContext
                                            principal
                                            userManager
                                            imageStorage
                                            avatarFile

                                    let! wechatQr =
                                        tryGetUploadedImageUrl
                                            httpContext
                                            principal
                                            userManager
                                            imageStorage
                                            wechatQrFile

                                    row.Name <- name
                                    row.Level <- level
                                    row.Specialty <- specialty
                                    row.Bio <- bio

                                    row.AvatarUrl <-
                                        match avatarUrl with
                                        | Some uploadedUrl -> uploadedUrl
                                        | None when clearAvatar -> null
                                        | None -> row.AvatarUrl

                                    row.WechatQr <-
                                        match wechatQr with
                                        | Some uploadedUrl -> uploadedUrl
                                        | None when clearWechatQr -> null
                                        | None -> row.WechatQr

                                    row.Quote <- quote
                                    row.UnlockCost <- unlockCost
                                    row.SortOrder <- sortOrder
                                    row.IsActive <- isActive
                                    row.UpdatedAt <- DateTimeOffset.UtcNow
                                    let! _ = db.SaveChangesAsync()

                                    return
                                        TypedResults.Redirect(
                                            counselorsPath.ToString()
                                            + QueryString(
                                                "?success=%E5%92%A8%E8%AF%A2%E5%B8%88%E5%B7%B2%E6%9B%B4%E6%96%B0"
                                            )
                                                .ToString()
                                        )
                                with
                                | :? ArgumentException as ex ->
                                    return
                                        TypedResults.Redirect(
                                            counselorsPath.ToString()
                                            + QueryString($"?error={Uri.EscapeDataString ex.Message}").ToString()
                                        )
                                | _ ->
                                    return
                                        TypedResults.Redirect(
                                            counselorsPath.ToString()
                                            + QueryString(
                                                "?error=%E5%9B%BE%E7%89%87%E4%B8%8A%E4%BC%A0%E5%A4%B1%E8%B4%A5%EF%BC%8C%E8%AF%B7%E7%A8%8D%E5%90%8E%E9%87%8D%E8%AF%95"
                                            )
                                                .ToString()
                                        )
                    })
        )
        |> ignore

        adminOps.MapPost(
            "/counselors/{id:guid}/delete",
            Func<HttpContext, Guid, AppDbContext, Task<RedirectHttpResult>>(fun _ id db ->
                task {
                    let! row = db.Counselors.SingleOrDefaultAsync(fun item -> item.Id = id)

                    if not (isNull row) then
                        row.IsDeleted <- true
                        row.DeletedAt <- Nullable DateTimeOffset.UtcNow
                        row.UpdatedAt <- DateTimeOffset.UtcNow
                        let! _ = db.SaveChangesAsync()
                        ()

                    return
                        TypedResults.Redirect(
                            counselorsPath.ToString()
                            + QueryString("?success=%E5%92%A8%E8%AF%A2%E5%B8%88%E5%B7%B2%E5%88%A0%E9%99%A4").ToString()
                        )
                })
        )
        |> ignore

    let map (basePath: PathString) (app: WebApplication) =
        let loginPath = basePath.Add(PathString "/login")
        let usersPath = basePath.Add(PathString "/users")
        let postsPath = basePath.Add(PathString "/posts")
        let topicsPath = basePath.Add(PathString "/topics")
        let counselorsPath = basePath.Add(PathString "/counselors")
        let questionsPath = basePath.Add(PathString "/questions")

        app.MapGet(
            loginPath.Value,
            Func<HttpContext, ContentHttpResult>(fun httpContext ->
                let antiforgeryInput = createAntiforgeryInput httpContext
                TypedResults.Content(renderLoginPage basePath "" antiforgeryInput, "text/html; charset=utf-8"))
        )
        |> ignore

        app.MapPost(
            loginPath.Value,
            Func<HttpContext, UserManager<AppUser>, SignInManager<AppUser>, Task<ContentOrRedirect>>
                (fun httpContext userManager signInManager ->
                    task {
                        let! form = httpContext.Request.ReadFormAsync()
                        let username = form["username"].ToString()
                        let password = form["password"].ToString()
                        let antiforgeryInput = createAntiforgeryInput httpContext

                        if String.IsNullOrWhiteSpace username || String.IsNullOrWhiteSpace password then
                            return
                                ContentOrRedirect.op_Implicit(
                                    TypedResults.Content(
                                        renderLoginPage basePath "用户名和密码不能为空" antiforgeryInput,
                                        "text/html; charset=utf-8"
                                    )
                                )
                        else
                            let! signInResult = signInManager.PasswordSignInAsync(username, password, true, true)

                            if signInResult.IsLockedOut then
                                return
                                    ContentOrRedirect.op_Implicit(
                                        TypedResults.Content(
                                            renderLoginPage basePath "账号已锁定，请稍后再试" antiforgeryInput,
                                            "text/html; charset=utf-8"
                                        )
                                    )
                            elif not signInResult.Succeeded then
                                return
                                    ContentOrRedirect.op_Implicit(
                                        TypedResults.Content(
                                            renderLoginPage basePath "用户名或密码错误" antiforgeryInput,
                                            "text/html; charset=utf-8"
                                        )
                                    )
                            else
                                let! user = userManager.FindByNameAsync username

                                if isNull user then
                                    do! signInManager.SignOutAsync()

                                    return
                                        ContentOrRedirect.op_Implicit(
                                            TypedResults.Content(
                                                renderLoginPage basePath "用户名或密码错误" antiforgeryInput,
                                                "text/html; charset=utf-8"
                                            )
                                        )
                                else
                                    let! isAdmin = userManager.IsInRoleAsync(user, Auth.RoleNames.Admin)

                                    if not isAdmin then
                                        do! signInManager.SignOutAsync()
                                        return
                                            ContentOrRedirect.op_Implicit(
                                                TypedResults.Content(renderUnauthorizedPage (), "text/html; charset=utf-8")
                                            )
                                    else
                                        return ContentOrRedirect.op_Implicit(TypedResults.Redirect(basePath.ToString()))
                    })
        )
        |> ignore

        let adminOps = app.MapGroup(basePath.Value).RequireAuthorization "OpsAdminOnly"

        adminOps.MapPost(
            "/logout",
            Func<SignInManager<AppUser>, Task<RedirectHttpResult>>(fun signInManager ->
                task {
                    do! signInManager.SignOutAsync()
                    return TypedResults.Redirect(loginPath.ToString())
                })
        )
        |> ignore

        adminOps.MapGet(
            "",
            Func<HttpContext, AppDbContext, Task<ContentHttpResult>>(fun httpContext db ->
                task {
                    let! stats = getDashboardStats db
                    let antiforgeryInput = createAntiforgeryInput httpContext

                    return
                        TypedResults.Content(
                            renderDashboard
                                basePath
                                stats.onlineUsers
                                stats.totalUsers
                                stats.newUsersToday
                                stats.nextDayRetention
                                stats.sevenDayRetention
                                stats.dau
                                stats.uv
                                stats.pv
                                stats.joyClicks
                                stats.highMomentClicks
                                stats.joyNowClicks
                                stats.testClicks
                                stats.postViewTotal
                                stats.postLikeTotal
                                stats.postCommentTotal
                                stats.postFavoriteTotal
                                antiforgeryInput,
                            "text/html; charset=utf-8"
                        )
                })
        )
        |> ignore

        adminOps.MapGet(
            "/users",
            Func<HttpContext, AppDbContext, Task<ContentHttpResult>>(fun httpContext db ->
                task {
                    let! users =
                        db.Users
                            .AsNoTracking()
                            .OrderByDescending(fun item -> item.RegisteredAt)
                            .Take(300)
                            .ToListAsync()

                    let userIds = users |> Seq.map (fun item -> item.Id) |> Seq.toArray

                    let! roleNameMap =
                        db.Roles
                            .AsNoTracking()
                            .ToDictionaryAsync(
                                (fun item -> item.Id),
                                (fun item -> if isNull item.Name then "" else item.Name)
                            )

                    let! userRoles =
                        db.UserRoles.AsNoTracking().Where(fun item -> userIds.Contains item.UserId).ToListAsync()

                    let rolesByUserId =
                        userRoles
                        |> Seq.groupBy (fun item -> item.UserId)
                        |> Seq.map (fun (userId, rows) ->
                            let roles =
                                rows
                                |> Seq.choose (fun row ->
                                    match roleNameMap.TryGetValue row.RoleId with
                                    | true, roleName when not (String.IsNullOrWhiteSpace roleName) -> Some roleName
                                    | _ -> None)
                                |> Seq.distinct
                                |> Seq.toArray

                            userId, roles)
                        |> Map.ofSeq

                    let antiforgeryInput = createAntiforgeryInput httpContext
                    let rowBuilder = StringBuilder()

                    for user in users do
                        let roles = rolesByUserId |> Map.tryFind user.Id |> Option.defaultValue [||]
                        let roleText = roles |> String.concat ", "
                        let isAdmin = roles |> Array.exists (fun role -> role = Auth.RoleNames.Admin)
                        let rolePath = usersPath.Add(PathString $"/{user.Id}/role")

                        let actionLabel = if isAdmin then "降为普通用户" else "设为管理员"

                        let nextRole =
                            if isAdmin then
                                Auth.RoleNames.User
                            else
                                Auth.RoleNames.Admin

                        rowBuilder.Append(
                            $"""
<tr>
  <td>{user.Id}</td>
  <td>{htmlEncode user.UserName}</td>
  <td>{htmlEncode roleText}</td>
  <td>
        <form method="post" action="{rolePath}" class="inline">
      {antiforgeryInput}
      <input type="hidden" name="role" value="{nextRole}" />
      <button class="btn" type="submit">{actionLabel}</button>
    </form>
  </td>
</tr>
"""
                        )
                        |> ignore

                    return
                        TypedResults.Content(
                            renderUsersPage basePath (rowBuilder.ToString()) antiforgeryInput,
                            "text/html; charset=utf-8"
                        )
                })
        )
        |> ignore

        adminOps.MapPost(
            "/users/{id:guid}/role",
            Func<HttpContext, Guid, UserManager<AppUser>, Task<RedirectHttpResult>>(fun httpContext id userManager ->
                task {
                    let! form = httpContext.Request.ReadFormAsync()
                    let targetRole = form["role"].ToString()
                    let! user = userManager.FindByIdAsync(id.ToString())

                    if isNull user then
                        return TypedResults.Redirect(usersPath.ToString())
                    else
                        let! currentRoles = userManager.GetRolesAsync user

                        for role in currentRoles do
                            if role <> targetRole then
                                let! _ = userManager.RemoveFromRoleAsync(user, role)
                                ()

                        if String.Equals(targetRole, Auth.RoleNames.Admin, StringComparison.OrdinalIgnoreCase) then
                            let! inAdmin = userManager.IsInRoleAsync(user, Auth.RoleNames.Admin)

                            if not inAdmin then
                                let! _ = userManager.AddToRoleAsync(user, Auth.RoleNames.Admin)
                                ()

                            return TypedResults.Redirect(usersPath.ToString())
                        else
                            let! inAdmin = userManager.IsInRoleAsync(user, Auth.RoleNames.Admin)

                            if inAdmin then
                                let! _ = userManager.RemoveFromRoleAsync(user, Auth.RoleNames.Admin)
                                ()

                            let! inUser = userManager.IsInRoleAsync(user, Auth.RoleNames.User)

                            if not inUser then
                                let! _ = userManager.AddToRoleAsync(user, Auth.RoleNames.User)
                                ()

                            return TypedResults.Redirect(usersPath.ToString())
                })
        )
        |> ignore

        adminOps.MapGet(
            "/posts",
            Func<HttpContext, AppDbContext, Task<ContentHttpResult>>(fun httpContext db ->
                task {
                    let antiforgeryInput = createAntiforgeryInput httpContext
                    let errorMessage = httpContext.Request.Query["error"].ToString().Trim()
                    let successMessage = httpContext.Request.Query["success"].ToString().Trim()
                    let authorFilter = httpContext.Request.Query["author"].ToString()

                    let featuredFilter =
                        match httpContext.Request.Query["featured"].ToString() with
                        | "featured"
                        | "normal"
                        | "all" as value -> value
                        | _ -> "all"

                    let imageFilter =
                        match httpContext.Request.Query["images"].ToString() with
                        | "with-images"
                        | "without-images"
                        | "all" as value -> value
                        | _ -> "all"

                    let deletedFilter =
                        match httpContext.Request.Query["deleted"].ToString() with
                        | "deleted"
                        | "all" as value -> value
                        | _ -> "active"

                    let noticeHtml =
                        if not (String.IsNullOrWhiteSpace errorMessage) then
                            $"<div class=\"notice notice-error\">{htmlEncode errorMessage}</div>"
                        elif not (String.IsNullOrWhiteSpace successMessage) then
                            $"<div class=\"notice notice-success\">{htmlEncode successMessage}</div>"
                        else
                            ""

                    let! posts =
                        db.Posts
                            .IgnoreQueryFilters()
                            .AsNoTracking()
                            .OrderByDescending(fun item -> item.CreatedAt)
                            .Take(1000)
                            .ToListAsync()

                    let authorIds =
                        posts |> Seq.map (fun item -> item.UserId) |> Seq.distinct |> Seq.toArray

                    let! authorMap =
                        db.UserProfiles
                            .AsNoTracking()
                            .Where(fun item -> authorIds.Contains(item.UserId))
                            .ToDictionaryAsync((fun item -> item.UserId), (fun item -> item.Name))

                    let filteredPosts =
                        posts
                        |> Seq.filter (fun post ->
                            match deletedFilter with
                            | "deleted" -> post.IsDeleted
                            | "all" -> true
                            | _ -> not post.IsDeleted)
                        |> Seq.filter (fun post ->
                            match featuredFilter with
                            | "featured" -> post.IsFeatured
                            | "normal" -> not post.IsFeatured
                            | _ -> true)
                        |> Seq.filter (fun post ->
                            let hasImages =
                                (not (isNull post.ImagesJson))
                                && (post.ImagesJson |> Array.exists (String.IsNullOrWhiteSpace >> not))

                            match imageFilter with
                            | "with-images" -> hasImages
                            | "without-images" -> not hasImages
                            | _ -> true)
                        |> Seq.filter (fun post ->
                            if String.IsNullOrWhiteSpace authorFilter then
                                true
                            else
                                let authorName =
                                    match authorMap.TryGetValue post.UserId with
                                    | true, value when not (String.IsNullOrWhiteSpace value) -> value
                                    | _ -> "匿名用户"

                                authorName.Contains(authorFilter, StringComparison.OrdinalIgnoreCase))
                        |> Seq.truncate 200
                        |> Seq.toArray

                    let filtersHtml =
                        $"""
<form method="get" action="{postsPath}">
  <div class="toolbar">
    <div>
      <label>作者</label>
      <input name="author" value="{htmlEncode authorFilter}" placeholder="按作者昵称筛选" />
    </div>
    <div>
      <label>精华状态</label>
      <select name="featured">
        <option value="all" {selectedIf featuredFilter "all"}>全部</option>
        <option value="featured" {selectedIf featuredFilter "featured"}>仅精华</option>
        <option value="normal" {selectedIf featuredFilter "normal"}>仅非精华</option>
      </select>
    </div>
    <div>
      <label>图片</label>
      <select name="images">
        <option value="all" {selectedIf imageFilter "all"}>全部</option>
        <option value="with-images" {selectedIf imageFilter "with-images"}>仅含图</option>
        <option value="without-images" {selectedIf imageFilter "without-images"}>仅无图</option>
      </select>
    </div>
    <div>
      <label>删除状态</label>
      <select name="deleted">
        <option value="active" {selectedIf deletedFilter "active"}>正常帖子</option>
        <option value="deleted" {selectedIf deletedFilter "deleted"}>回收站</option>
        <option value="all" {selectedIf deletedFilter "all"}>全部</option>
      </select>
    </div>
    <div class="toolbar-actions">
      <button class="btn btn-primary" type="submit">筛选</button>
      <a class="btn" href="{postsPath}">重置</a>
    </div>
  </div>
</form>
<div class="hint">当前显示 {filteredPosts.Length} 条帖子（最多展示 200 条，查询范围为最近 1000 条帖子）。</div>
"""

                    let rowBuilder = StringBuilder()

                    for post in filteredPosts do
                        let author =
                            match authorMap.TryGetValue post.UserId with
                            | true, value when not (String.IsNullOrWhiteSpace value) -> value
                            | _ -> "匿名用户"

                        let isFeaturedChecked = if post.IsFeatured then "checked" else ""
                        let featurePath = postsPath.Add(PathString($"/{post.Id}/feature"))
                        let deletePath = postsPath.Add(PathString($"/{post.Id}/delete"))
                        let restorePath = postsPath.Add(PathString($"/{post.Id}/restore"))

                        let previewContent =
                            if String.IsNullOrWhiteSpace post.Content then
                                "(图片帖)"
                            elif post.Content.Length > 70 then
                                post.Content.Substring(0, 70) + "..."
                            else
                                post.Content

                        let deletedHtml =
                            if post.IsDeleted then
                                $"<span class=\"badge badge-danger\">是</span><div class=\"hint\">删除于 {formatNullableDateTime post.DeletedAt}</div>"
                            else
                                "<span class=\"badge badge-success\">否</span>"

                        let engagementHtml =
                            $"<div class=\"meta-list\"><div>点赞 {post.LikeCount}</div><div>评论 {post.CommentCount}</div><div class=\"hint\">收藏 {post.FavoriteCount} / 浏览 {post.ViewCount}</div></div>"

                        let actionsHtml =
                            if post.IsDeleted then
                                $"""
<div class="ops-stack">
  <form method="post" action="{restorePath}" class="inline">
    {antiforgeryInput}
    <button class="btn btn-primary" type="submit">恢复</button>
  </form>
</div>
"""
                            else
                                $"""
<div class="ops-stack">
  <form method="post" action="{featurePath}" class="inline">
    {antiforgeryInput}
    <label class="inline">
      <input type="checkbox" name="featured" value="true" {isFeaturedChecked} />
      精华帖
    </label>
    <button class="btn" type="submit">保存</button>
  </form>
  <form method="post" action="{deletePath}" class="inline" onsubmit="return confirm('确定将这条帖子移入回收站吗？');">
    {antiforgeryInput}
    <button class="btn btn-danger" type="submit">移入回收站</button>
  </form>
</div>
"""

                        rowBuilder.Append(
                            $"""
<tr>
  <td>{post.Id}</td>
  <td>{htmlEncode author}</td>
  <td>{htmlEncode previewContent}</td>
  <td>{formatDateTime post.CreatedAt}</td>
  <td>{deletedHtml}</td>
  <td>{engagementHtml}</td>
  <td>{renderPostImages post.ImagesJson}</td>
  <td>{actionsHtml}</td>
</tr>
"""
                        )
                        |> ignore

                    return
                        TypedResults.Content(
                            renderPostsPage basePath noticeHtml filtersHtml (rowBuilder.ToString()) antiforgeryInput,
                            "text/html; charset=utf-8"
                        )
                })
        )
        |> ignore

        adminOps.MapPost(
            "/posts/{id:guid}/feature",
            Func<HttpContext, Guid, AppDbContext, Task<RedirectHttpResult>>(fun httpContext id db ->
                task {
                    let! post = db.Posts.SingleOrDefaultAsync(fun item -> item.Id = id)

                    if not (isNull post) then
                        let! form = httpContext.Request.ReadFormAsync()

                        let featured =
                            String.Equals(form["featured"].ToString(), "true", StringComparison.OrdinalIgnoreCase)

                        post.IsFeatured <- featured

                        if featured then
                            post.FeaturedAt <- Nullable DateTimeOffset.UtcNow
                        else
                            post.FeaturedAt <- Nullable<DateTimeOffset>()

                        post.UpdatedAt <- DateTimeOffset.UtcNow
                        let! _ = db.SaveChangesAsync()
                        ()

                    return TypedResults.Redirect(postsPath.ToString())
                })
        )
        |> ignore

        adminOps.MapPost(
            "/posts/{id:guid}/delete",
            Func<HttpContext, Guid, AppDbContext, Task<RedirectHttpResult>>(fun httpContext id db ->
                task {
                    let! post = db.Posts.IgnoreQueryFilters().SingleOrDefaultAsync(fun item -> item.Id = id)

                    if isNull post then
                        return
                            TypedResults.Redirect(
                                postsPath.ToString()
                                + QueryString("?error=%E5%B8%96%E5%AD%90%E4%B8%8D%E5%AD%98%E5%9C%A8").ToString()
                            )
                    elif post.IsDeleted then
                        return
                            TypedResults.Redirect(
                                postsPath.ToString()
                                + QueryString(
                                    "?error=%E8%AF%A5%E5%B8%96%E5%AD%90%E5%B7%B2%E5%9C%A8%E5%9B%9E%E6%94%B6%E7%AB%99"
                                )
                                    .ToString()
                            )
                    else
                        post.IsDeleted <- true
                        post.DeletedAt <- Nullable DateTimeOffset.UtcNow
                        post.UpdatedAt <- DateTimeOffset.UtcNow
                        let! _ = db.SaveChangesAsync()

                        return
                            TypedResults.Redirect(
                                postsPath.ToString()
                                + QueryString(
                                    "?success=%E5%B8%96%E5%AD%90%E5%B7%B2%E7%A7%BB%E5%85%A5%E5%9B%9E%E6%94%B6%E7%AB%99"
                                )
                                    .ToString()
                            )
                })
        )
        |> ignore

        adminOps.MapPost(
            "/posts/{id:guid}/restore",
            Func<HttpContext, Guid, AppDbContext, Task<RedirectHttpResult>>(fun httpContext id db ->
                task {
                    let! post = db.Posts.IgnoreQueryFilters().SingleOrDefaultAsync(fun item -> item.Id = id)

                    if isNull post then
                        return
                            TypedResults.Redirect(
                                postsPath.ToString()
                                + QueryString("?error=%E5%B8%96%E5%AD%90%E4%B8%8D%E5%AD%98%E5%9C%A8").ToString()
                            )
                    elif not post.IsDeleted then
                        return
                            TypedResults.Redirect(
                                postsPath.ToString()
                                + QueryString(
                                    "?error=%E8%AF%A5%E5%B8%96%E5%AD%90%E4%B8%8D%E5%9C%A8%E5%9B%9E%E6%94%B6%E7%AB%99"
                                )
                                    .ToString()
                            )
                    else
                        post.IsDeleted <- false
                        post.DeletedAt <- Nullable<DateTimeOffset>()
                        post.UpdatedAt <- DateTimeOffset.UtcNow

                        let! deletedComments =
                            db.Comments
                                .IgnoreQueryFilters()
                                .Where(fun item -> item.PostId = id && item.IsDeleted)
                                .ToListAsync()

                        for comment in deletedComments do
                            comment.IsDeleted <- false
                            comment.DeletedAt <- Nullable<DateTimeOffset>()

                        let! _ = db.SaveChangesAsync()

                        return
                            TypedResults.Redirect(
                                postsPath.ToString()
                                + QueryString(
                                    "?success=%E5%B8%96%E5%AD%90%E5%B7%B2%E4%BB%8E%E5%9B%9E%E6%94%B6%E7%AB%99%E6%81%A2%E5%A4%8D"
                                )
                                    .ToString()
                            )
                })
        )
        |> ignore

        adminOps.MapGet(
            "/topics",
            Func<HttpContext, AppDbContext, Task<ContentHttpResult>>(fun httpContext db ->
                task {
                    let! rows =
                        db.HotTopics
                            .AsNoTracking()
                            .OrderBy(fun item -> item.SortOrder)
                            .ThenByDescending(fun item -> item.CreatedAt)
                            .Take(300)
                            .ToListAsync()

                    let antiforgeryInput = createAntiforgeryInput httpContext
                    let errorMessage = httpContext.Request.Query["error"].ToString().Trim()
                    let successMessage = httpContext.Request.Query["success"].ToString().Trim()

                    let noticeHtml =
                        if not (String.IsNullOrWhiteSpace errorMessage) then
                            $"<div class=\"notice notice-error\">{htmlEncode errorMessage}</div>"
                        elif not (String.IsNullOrWhiteSpace successMessage) then
                            $"<div class=\"notice notice-success\">{htmlEncode successMessage}</div>"
                        else
                            ""

                    let nextSortOrder =
                        rows |> Seq.map (fun item -> item.SortOrder) |> Seq.fold max -1 |> (+) 1

                    let createPath = topicsPath.Add(PathString "/create")

                    let createFormHtml =
                        $"""
<form method="post" action="{createPath}">
  {antiforgeryInput}
  <div class="grid">
    <div>
      <label>话题名称</label>
      <input name="title" placeholder="例如：不结婚的生活有多爽？" maxlength="{CommunityTopics.MaxTopicLength}" />
    </div>
    <div>
      <label>排序</label>
      <input name="sortOrder" type="number" value="{nextSortOrder}" />
    </div>
  </div>
  <div style="margin-top:10px;" class="inline">
    <label class="inline"><input type="checkbox" name="isActive" value="true" checked /> 启用</label>
    <button class="btn btn-primary" type="submit">新增热议话题</button>
  </div>
</form>
"""

                    let rowBuilder = StringBuilder()

                    for row in rows do
                        let updatePath = topicsPath.Add(PathString $"/{row.Id}/update")
                        let deletePath = topicsPath.Add(PathString $"/{row.Id}/delete")
                        let checkedAttr = if row.IsActive then "checked" else ""

                        rowBuilder.Append(
                            $"""
<tr>
  <td>
    <input name="title" form="update-topic-{row.Id}" value="{htmlEncode row.Title}" maxlength="{CommunityTopics.MaxTopicLength}" />
  </td>
  <td>
    <input name="sortOrder" type="number" form="update-topic-{row.Id}" value="{row.SortOrder}" />
  </td>
  <td>
    <form id="update-topic-{row.Id}" method="post" action="{updatePath}" class="inline">
      {antiforgeryInput}
      <label class="inline"><input type="checkbox" name="isActive" value="true" {checkedAttr} /> 启用</label>
      <button class="btn" type="submit">保存</button>
    </form>
  </td>
  <td>{formatDateTime row.UpdatedAt}</td>
  <td>
    <form method="post" action="{deletePath}" class="inline" onsubmit="return confirm('确认删除这个热议话题吗？');">
      {antiforgeryInput}
      <button class="btn btn-danger" type="submit">删除</button>
    </form>
  </td>
</tr>
"""
                        )
                        |> ignore

                    return
                        TypedResults.Content(
                            renderTopicsPage
                                basePath
                                noticeHtml
                                createFormHtml
                                (rowBuilder.ToString())
                                antiforgeryInput,
                            "text/html; charset=utf-8"
                        )
                })
        )
        |> ignore

        mapCounselorsAdmin basePath counselorsPath adminOps

        adminOps.MapPost(
            "/topics/create",
            Func<HttpContext, ClaimsPrincipal, UserManager<AppUser>, AppDbContext, Task<RedirectHttpResult>>
                (fun httpContext principal userManager db ->
                    task {
                        let! form = httpContext.Request.ReadFormAsync()
                        let title = form["title"].ToString()
                        let sortOrder = Int32.Parse(form["sortOrder"].ToString())

                        let isActive =
                            String.Equals(form["isActive"].ToString(), "true", StringComparison.OrdinalIgnoreCase)

                        match validateHotTopicTitle title with
                        | Error message ->
                            return
                                TypedResults.Redirect(
                                    topicsPath.ToString()
                                    + QueryString($"?error={Uri.EscapeDataString message}").ToString()
                                )
                        | Ok normalizedTitle ->
                            let! exists = db.HotTopics.AnyAsync(fun item -> item.Title = normalizedTitle)

                            if exists then
                                return
                                    TypedResults.Redirect(
                                        topicsPath.ToString()
                                        + QueryString(
                                            "?error=%E8%AF%A5%E7%83%AD%E8%AE%AE%E8%AF%9D%E9%A2%98%E5%B7%B2%E5%AD%98%E5%9C%A8"
                                        )
                                            .ToString()
                                    )
                            else
                                let now = DateTimeOffset.UtcNow
                                let userId = userManager.GetUserId principal |> Guid.Parse

                                db.HotTopics.Add(
                                    HotTopicEntity(
                                        Title = normalizedTitle,
                                        SortOrder = sortOrder,
                                        IsActive = isActive,
                                        CreatedBy = userId,
                                        CreatedAt = now,
                                        UpdatedAt = now
                                    )
                                )
                                |> ignore

                                let! _ = db.SaveChangesAsync()

                                return
                                    TypedResults.Redirect(
                                        topicsPath.ToString()
                                        + QueryString(
                                            "?success=%E7%83%AD%E8%AE%AE%E8%AF%9D%E9%A2%98%E5%B7%B2%E6%96%B0%E5%A2%9E"
                                        )
                                            .ToString()
                                    )
                    })
        )
        |> ignore

        adminOps.MapPost(
            "/topics/{id:guid}/update",
            Func<HttpContext, Guid, AppDbContext, Task<RedirectHttpResult>>(fun httpContext id db ->
                task {
                    let! row = db.HotTopics.SingleOrDefaultAsync(fun item -> item.Id = id)

                    if isNull row then
                        return
                            TypedResults.Redirect(
                                topicsPath.ToString()
                                + QueryString("?error=%E7%83%AD%E8%AE%AE%E8%AF%9D%E9%A2%98%E4%B8%8D%E5%AD%98%E5%9C%A8")
                                    .ToString()
                            )
                    else
                        let! form = httpContext.Request.ReadFormAsync()
                        let title = form["title"].ToString()
                        let sortOrder = Int32.Parse(form["sortOrder"].ToString())

                        let isActive =
                            String.Equals(form["isActive"].ToString(), "true", StringComparison.OrdinalIgnoreCase)

                        match validateHotTopicTitle title with
                        | Error message ->
                            return
                                TypedResults.Redirect(
                                    topicsPath.ToString()
                                    + QueryString($"?error={Uri.EscapeDataString message}").ToString()
                                )
                        | Ok normalizedTitle ->
                            let! exists =
                                db.HotTopics.AnyAsync(fun item -> item.Id <> id && item.Title = normalizedTitle)

                            if exists then
                                return
                                    TypedResults.Redirect(
                                        topicsPath.ToString()
                                        + QueryString(
                                            "?error=%E5%B7%B2%E6%9C%89%E5%85%B6%E4%BB%96%E7%83%AD%E8%AE%AE%E8%AF%9D%E9%A2%98%E4%BD%BF%E7%94%A8%E5%90%8C%E5%90%8D"
                                        )
                                            .ToString()
                                    )
                            else
                                row.Title <- normalizedTitle
                                row.SortOrder <- sortOrder
                                row.IsActive <- isActive
                                row.UpdatedAt <- DateTimeOffset.UtcNow
                                let! _ = db.SaveChangesAsync()

                                return
                                    TypedResults.Redirect(
                                        topicsPath.ToString()
                                        + QueryString(
                                            "?success=%E7%83%AD%E8%AE%AE%E8%AF%9D%E9%A2%98%E5%B7%B2%E6%9B%B4%E6%96%B0"
                                        )
                                            .ToString()
                                    )
                })
        )
        |> ignore

        adminOps.MapPost(
            "/topics/{id:guid}/delete",
            Func<HttpContext, Guid, AppDbContext, Task<RedirectHttpResult>>(fun httpContext id db ->
                task {
                    let! row = db.HotTopics.SingleOrDefaultAsync(fun item -> item.Id = id)

                    if not (isNull row) then
                        row.IsDeleted <- true
                        row.DeletedAt <- Nullable DateTimeOffset.UtcNow
                        row.UpdatedAt <- DateTimeOffset.UtcNow
                        let! _ = db.SaveChangesAsync()
                        ()

                    return
                        TypedResults.Redirect(
                            topicsPath.ToString()
                            + QueryString("?success=%E7%83%AD%E8%AE%AE%E8%AF%9D%E9%A2%98%E5%B7%B2%E5%88%A0%E9%99%A4")
                                .ToString()
                        )
                })
        )
        |> ignore

        adminOps.MapGet(
            "/questions",
            Func<HttpContext, AppDbContext, Task<ContentHttpResult>>(fun httpContext db ->
                task {
                    let! rows =
                        db.TestDefinitions.AsNoTracking().OrderBy(fun item -> item.TestType).Take(500).ToListAsync()

                    let antiforgeryInput = createAntiforgeryInput httpContext
                    let errorMessage = httpContext.Request.Query["error"].ToString().Trim()
                    let successMessage = httpContext.Request.Query["success"].ToString().Trim()

                    let noticeHtml =
                        if not (String.IsNullOrWhiteSpace errorMessage) then
                            $"<div class=\"notice notice-error\">{htmlEncode errorMessage}</div>"
                        elif not (String.IsNullOrWhiteSpace successMessage) then
                            $"<div class=\"notice notice-success\">{htmlEncode successMessage}</div>"
                        else
                            ""

                    let createQuestionExample: TestQuestion array =
                        [| { Id = "joy-1"
                             Order = 1
                             Text = "这里填一条示例题目"
                             Options =
                               [| { Label = "A"
                                    Text = "完全不符合"
                                    Score = 1 }
                                  { Label = "B"; Text = "有点像"; Score = 2 }
                                  { Label = "C"
                                    Text = "比较符合"
                                    Score = 3 }
                                  { Label = "D"
                                    Text = "非常符合"
                                    Score = 4 } |] } |]

                    let createLevelExample: ResultLevel array =
                        [| { MinScore = 4
                             MaxScore = 8
                             Title = "示例分层"
                             Subtitle = "这里填结果副标题"
                             InnerMonologues = [| "一句内心独白" |]
                             Analysis = "这里填结果分析"
                             ActionPlan =
                               [| { Day = 1
                                    Title = "第一天"
                                    Description = "这里填行动建议" } |] } |]

                    let createPath = questionsPath.Add(PathString "/create")

                    let createFormHtml =
                        $"""
<form method="post" action="{createPath}">
  {antiforgeryInput}
  <div class="grid" style="margin-bottom:10px;">
    <div>
      <label>测试类型</label>
      <input name="testType" placeholder="joy-score" />
    </div>
    <div>
      <label>测试标题</label>
      <input name="title" placeholder="爽度测试" />
    </div>
    <div>
      <label>每日次数限制</label>
      <input name="dailyLimit" type="number" value="1" min="1" />
    </div>
    <div>
      <label>完成奖励积分</label>
      <input name="pointsPerCompletion" type="number" value="5" min="0" />
    </div>
  </div>
  <div style="margin-bottom:10px;">
    <label>题目(JSON 数组)</label>
    <textarea class="json-box" name="questionsJson">{htmlEncode (toPrettyJson createQuestionExample)}</textarea>
  </div>
  <div style="margin-bottom:10px;">
    <label>结果分层(JSON 数组)</label>
    <textarea class="json-box" name="resultLevelsJson">{htmlEncode (toPrettyJson createLevelExample)}</textarea>
  </div>
  <label class="inline"><input type="checkbox" name="isActive" value="true" checked /> 启用</label>
  <div style="margin-top:10px;">
    <button class="btn btn-primary" type="submit">新增测试</button>
  </div>
</form>
"""

                    let rowBuilder = StringBuilder()

                    for row in rows do
                        let checkedAttr = if row.IsActive then "checked" else ""
                        let updatePath = questionsPath.Add(PathString($"/{row.Id}/update"))
                        let deletePath = questionsPath.Add(PathString($"/{row.Id}/delete"))

                        let questionsJson =
                            if isNull row.Questions then
                                "[]"
                            else
                                row.Questions |> Seq.toArray |> toPrettyJson

                        let resultLevelsJson =
                            if isNull row.ResultLevels then
                                "[]"
                            else
                                row.ResultLevels |> Seq.toArray |> toPrettyJson

                        rowBuilder.Append(
                            $"""
<tr>
  <td>
    <input name="testType" form="update-{row.Id}" value="{htmlEncode row.TestType}" />
  </td>
  <td>
    <div style="margin-bottom:8px;">
      <label>标题</label>
      <input name="title" form="update-{row.Id}" value="{htmlEncode row.Title}" />
    </div>
    <div class="grid">
      <div>
        <label>每日限制</label>
        <input name="dailyLimit" type="number" min="1" form="update-{row.Id}" value="{row.DailyLimit}" />
      </div>
      <div>
        <label>奖励积分</label>
        <input name="pointsPerCompletion" type="number" min="0" form="update-{row.Id}" value="{row.PointsPerCompletion}" />
      </div>
    </div>
  </td>
  <td><textarea class="json-box" name="questionsJson" form="update-{row.Id}">{htmlEncode questionsJson}</textarea></td>
  <td><textarea class="json-box" name="resultLevelsJson" form="update-{row.Id}">{htmlEncode resultLevelsJson}</textarea></td>
  <td>
        <form id="update-{row.Id}" method="post" action="{updatePath}" class="inline">
      {antiforgeryInput}
      <label class="inline"><input type="checkbox" name="isActive" value="true" {checkedAttr} /> 启用</label>
      <button class="btn" type="submit">保存</button>
    </form>
  </td>
  <td>
        <form method="post" action="{deletePath}" class="inline">
      {antiforgeryInput}
      <button class="btn" type="submit">删除</button>
    </form>
  </td>
</tr>
"""
                        )
                        |> ignore

                    return
                        TypedResults.Content(
                            renderQuestionsPage
                                basePath
                                noticeHtml
                                createFormHtml
                                (rowBuilder.ToString())
                                antiforgeryInput,
                            "text/html; charset=utf-8"
                        )
                })
        )
        |> ignore

        adminOps.MapPost(
            "/questions/create",
            Func<HttpContext, AppDbContext, Task<RedirectHttpResult>>(fun httpContext db ->
                task {
                    let! form = httpContext.Request.ReadFormAsync()
                    let testType = form["testType"].ToString()
                    let title = form["title"].ToString()
                    let dailyLimit = Int32.Parse(form["dailyLimit"].ToString())

                    let pointsPerCompletion = Int32.Parse(form["pointsPerCompletion"].ToString())

                    let questionsJson = form["questionsJson"].ToString()
                    let resultLevelsJson = form["resultLevelsJson"].ToString()

                    let isActive =
                        String.Equals(form["isActive"].ToString(), "true", StringComparison.OrdinalIgnoreCase)

                    match
                        tryParseJson<TestQuestion array> questionsJson,
                        tryParseJson<ResultLevel array> resultLevelsJson
                    with
                    | Error _, _
                    | _, Error _ ->
                        return
                            TypedResults.Redirect(
                                questionsPath.ToString()
                                + QueryString(
                                    "?error=%E9%85%8D%E7%BD%AE%20JSON%20%E6%A0%BC%E5%BC%8F%E4%B8%8D%E6%AD%A3%E7%A1%AE"
                                )
                                    .ToString()
                            )
                    | Ok parsedQuestions, Ok parsedLevels ->
                        if isNull parsedQuestions || isNull parsedLevels then
                            return
                                TypedResults.Redirect(
                                    questionsPath.ToString()
                                    + QueryString(
                                        "?error=%E9%85%8D%E7%BD%AE%20JSON%20%E4%B8%8D%E8%83%BD%E4%B8%BA%20null"
                                    )
                                        .ToString()
                                )
                        else
                            match validateTestDefinition testType title parsedQuestions parsedLevels with
                            | Error message ->
                                return
                                    TypedResults.Redirect(
                                        questionsPath.ToString()
                                        + QueryString($"?error={Uri.EscapeDataString message}").ToString()
                                    )
                            | Ok() ->
                                let! exists = db.TestDefinitions.AnyAsync(fun item -> item.TestType = testType)

                                if exists then
                                    return
                                        TypedResults.Redirect(
                                            questionsPath.ToString()
                                            + QueryString(
                                                "?error=%E6%B5%8B%E8%AF%95%E7%B1%BB%E5%9E%8B%E5%B7%B2%E5%AD%98%E5%9C%A8"
                                            )
                                                .ToString()
                                        )
                                else
                                    let now = DateTimeOffset.UtcNow

                                    db.TestDefinitions.Add(
                                        TestDefinitionEntity(
                                            TestType = testType,
                                            Title = title,
                                            Questions = ResizeArray parsedQuestions,
                                            ResultLevels = ResizeArray parsedLevels,
                                            DailyLimit = dailyLimit,
                                            PointsPerCompletion = pointsPerCompletion,
                                            IsActive = isActive,
                                            CreatedAt = now,
                                            UpdatedAt = now
                                        )
                                    )
                                    |> ignore

                                    let! _ = db.SaveChangesAsync()

                                    return
                                        TypedResults.Redirect(
                                            questionsPath.ToString()
                                            + QueryString("?success=%E6%B5%8B%E8%AF%95%E5%B7%B2%E6%96%B0%E5%A2%9E")
                                                .ToString()
                                        )
                })
        )
        |> ignore

        adminOps.MapPost(
            "/questions/{id:guid}/update",
            Func<HttpContext, Guid, AppDbContext, Task<RedirectHttpResult>>(fun httpContext id db ->
                task {
                    let! row = db.TestDefinitions.SingleOrDefaultAsync(fun item -> item.Id = id)

                    if isNull row then
                        return
                            TypedResults.Redirect(
                                questionsPath.ToString()
                                + QueryString("?error=%E6%B5%8B%E8%AF%95%E4%B8%8D%E5%AD%98%E5%9C%A8").ToString()
                            )
                    else
                        let! form = httpContext.Request.ReadFormAsync()
                        let testType = form["testType"].ToString()
                        let title = form["title"].ToString()
                        let dailyLimit = Int32.Parse(form["dailyLimit"].ToString())

                        let pointsPerCompletion = Int32.Parse(form["pointsPerCompletion"].ToString())

                        let questionsJson = form["questionsJson"].ToString()
                        let resultLevelsJson = form["resultLevelsJson"].ToString()

                        let isActive =
                            String.Equals(form["isActive"].ToString(), "true", StringComparison.OrdinalIgnoreCase)

                        match
                            tryParseJson<TestQuestion array> questionsJson,
                            tryParseJson<ResultLevel array> resultLevelsJson
                        with
                        | Error _, _
                        | _, Error _ ->
                            return
                                TypedResults.Redirect(
                                    questionsPath.ToString()
                                    + QueryString(
                                        "?error=%E9%85%8D%E7%BD%AE%20JSON%20%E6%A0%BC%E5%BC%8F%E4%B8%8D%E6%AD%A3%E7%A1%AE"
                                    )
                                        .ToString()
                                )
                        | Ok parsedQuestions, Ok parsedLevels ->
                            if isNull parsedQuestions || isNull parsedLevels then
                                return
                                    TypedResults.Redirect(
                                        questionsPath.ToString()
                                        + QueryString(
                                            "?error=%E9%85%8D%E7%BD%AE%20JSON%20%E4%B8%8D%E8%83%BD%E4%B8%BA%20null"
                                        )
                                            .ToString()
                                    )
                            else
                                match validateTestDefinition testType title parsedQuestions parsedLevels with
                                | Error message ->
                                    return
                                        TypedResults.Redirect(
                                            questionsPath.ToString()
                                            + QueryString($"?error={Uri.EscapeDataString message}").ToString()
                                        )
                                | Ok() ->
                                    let! exists =
                                        db.TestDefinitions.AnyAsync(fun item ->
                                            item.Id <> id && item.TestType = testType)

                                    if exists then
                                        return
                                            TypedResults.Redirect(
                                                questionsPath.ToString()
                                                + QueryString(
                                                    "?error=%E5%B7%B2%E6%9C%89%E5%85%B6%E4%BB%96%E6%B5%8B%E8%AF%95%E4%BD%BF%E7%94%A8%E5%90%8C%E7%B1%BB%E5%9E%8B"
                                                )
                                                    .ToString()
                                            )
                                    else
                                        row.TestType <- testType
                                        row.Title <- title
                                        row.Questions <- ResizeArray parsedQuestions
                                        row.ResultLevels <- ResizeArray parsedLevels
                                        row.DailyLimit <- dailyLimit
                                        row.PointsPerCompletion <- pointsPerCompletion
                                        row.IsActive <- isActive
                                        row.UpdatedAt <- DateTimeOffset.UtcNow
                                        let! _ = db.SaveChangesAsync()

                                        return
                                            TypedResults.Redirect(
                                                questionsPath.ToString()
                                                + QueryString("?success=%E6%B5%8B%E8%AF%95%E5%B7%B2%E6%9B%B4%E6%96%B0")
                                                    .ToString()
                                            )
                })
        )
        |> ignore

        adminOps.MapPost(
            "/questions/{id:guid}/delete",
            Func<HttpContext, Guid, AppDbContext, Task<RedirectHttpResult>>(fun httpContext id db ->
                task {
                    let! row = db.TestDefinitions.SingleOrDefaultAsync(fun item -> item.Id = id)

                    if not (isNull row) then
                        db.TestDefinitions.Remove row |> ignore
                        let! _ = db.SaveChangesAsync()
                        ()

                    return
                        TypedResults.Redirect(
                            questionsPath.ToString()
                            + QueryString("?success=%E6%B5%8B%E8%AF%95%E5%B7%B2%E5%88%A0%E9%99%A4").ToString()
                        )
                })
        )
        |> ignore

