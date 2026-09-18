namespace Backend

open System
open System.ClientModel
open System.Diagnostics
open System.Threading
open System.Threading.Tasks
open Microsoft.AspNetCore.Authentication.Cookies
open Microsoft.AspNetCore.Antiforgery
open Microsoft.AspNetCore.Authorization
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Diagnostics.HealthChecks
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Http.HttpResults
open Microsoft.AspNetCore.Identity
open Microsoft.EntityFrameworkCore
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Diagnostics.HealthChecks
open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open Microsoft.Extensions.Options
open Microsoft.Extensions.AI
open Microsoft.OpenApi
open Npgsql
open OpenAI
open OpenAI.Chat
open OpenTelemetry.Exporter
open OpenTelemetry.Logs
open OpenTelemetry.Metrics
open OpenTelemetry.Resources
open OpenTelemetry.Trace

module Program =
    let private shouldIgnoreTracingPath (path: PathString) =
        path.StartsWithSegments(PathString "/health/live")
        || path.StartsWithSegments(PathString "/health/ready")
        || path.StartsWithSegments(PathString "/favicon.ico")

    type DatabaseHealthCheck(scopeFactory: IServiceScopeFactory) =
        interface IHealthCheck with
            member _.CheckHealthAsync(_context, cancellationToken) =
                task {
                    use scope = scopeFactory.CreateScope()
                    let dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>()

                    try
                        let! canConnect = dbContext.Database.CanConnectAsync cancellationToken

                        if canConnect then
                            return HealthCheckResult.Healthy "postgres connection is available"
                        else
                            return HealthCheckResult.Unhealthy "postgres connection failed"
                    with ex ->
                        return HealthCheckResult.Unhealthy("postgres health check threw an exception", ex)
                }

    let private ensureRoleExists (roleManager: RoleManager<IdentityRole<Guid>>) (roleName: string) =
        task {
            let! exists = roleManager.RoleExistsAsync roleName

            if not exists then
                let! createResult = roleManager.CreateAsync(IdentityRole<Guid>(Name = roleName))

                if not createResult.Succeeded then
                    let detail =
                        createResult.Errors
                        |> Seq.map (fun item -> item.Description)
                        |> String.concat "; "

                    failwith $"failed to create identity role {roleName}: {detail}"
        }

    let private ensureIdentitySucceeded (operation: string) (result: IdentityResult) =
        if not result.Succeeded then
            let detail = Auth.toIdentityErrorDetail result
            failwith $"{operation}: {detail}"

    let private seedIdentityRoles (app: WebApplication) =
        task {
            use scope = app.Services.CreateScope()

            let roleManager =
                scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>()

            do! ensureRoleExists roleManager Auth.RoleNames.User
            do! ensureRoleExists roleManager Auth.RoleNames.Admin
        }

    let private seedAdminUser (app: WebApplication) =
        task {
            use scope = app.Services.CreateScope()

            let userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>()

            let adminAccountOptions =
                scope.ServiceProvider.GetRequiredService<IOptions<AppOptions.AdminAccountOptions>>().Value

            let username = adminAccountOptions.Username
            let password = adminAccountOptions.Password

            let! existing = userManager.FindByNameAsync username

            if isNull existing then
                let user = AppUser(UserName = username)
                let! createResult = userManager.CreateAsync(user, password)
                do ensureIdentitySucceeded $"failed to seed admin user {username}" createResult

                let! addRoleResult = userManager.AddToRoleAsync(user, Auth.RoleNames.Admin)
                do ensureIdentitySucceeded $"failed to assign admin role for seeded user {username}" addRoleResult

                app.Logger.LogInformation("Seeded admin user {Username} ({UserId})", user.UserName, user.Id)
            else
                let! isAdmin = userManager.IsInRoleAsync(existing, Auth.RoleNames.Admin)

                if not isAdmin then
                    let! addRoleResult = userManager.AddToRoleAsync(existing, Auth.RoleNames.Admin)
                    do ensureIdentitySucceeded $"failed to assign admin role for existing user {username}" addRoleResult

                    app.Logger.LogInformation(
                        "Assigned admin role to existing user {Username} ({UserId})",
                        existing.UserName,
                        existing.Id
                    )

                let! passwordMatched = userManager.CheckPasswordAsync(existing, password)

                if not passwordMatched then
                    let! resetToken = userManager.GeneratePasswordResetTokenAsync existing
                    let! resetResult = userManager.ResetPasswordAsync(existing, resetToken, password)
                    do ensureIdentitySucceeded $"failed to sync admin password for existing user {username}" resetResult

                    app.Logger.LogWarning(
                        "Synchronized admin password from configuration for existing user {Username} ({UserId})",
                        existing.UserName,
                        existing.Id
                    )

                let! clearLockoutResult = userManager.SetLockoutEndDateAsync(existing, Nullable<DateTimeOffset>())

                do
                    ensureIdentitySucceeded
                        $"failed to clear admin lockout for existing user {username}"
                        clearLockoutResult

                let! clearFailedCountResult = userManager.ResetAccessFailedCountAsync existing

                do
                    ensureIdentitySucceeded
                        $"failed to reset access failed count for existing user {username}"
                        clearFailedCountResult

                app.Logger.LogInformation("Admin user initialized for username {Username}", existing.UserName)
        }

    let private ensureStorageReady (app: WebApplication) =
        task {
            use scope = app.Services.CreateScope()

            let bootstrapper =
                scope.ServiceProvider.GetRequiredService<Storage.IStorageBootstrapper>()

            do! bootstrapper.EnsureBucketAsync CancellationToken.None
        }

    let private runMigrations (app: WebApplication) =
        task {
            use scope = app.Services.CreateScope()
            let db = scope.ServiceProvider.GetRequiredService<AppDbContext>()
            do! db.Database.MigrateAsync()
            app.Logger.LogInformation "Database migration completed successfully."
        }

    [<EntryPoint>]
    let main args =
        let migrateOnly = args |> Array.contains "--migrate"

        Activity.DefaultIdFormat <- ActivityIdFormat.W3C
        Activity.ForceDefaultIdFormat <- true

        let builder = WebApplication.CreateBuilder args

        builder.Logging.Configure(fun options ->
            options.ActivityTrackingOptions <-
                ActivityTrackingOptions.TraceId
                ||| ActivityTrackingOptions.SpanId
                ||| ActivityTrackingOptions.ParentId
                ||| ActivityTrackingOptions.TraceState
                ||| ActivityTrackingOptions.Tags
                ||| ActivityTrackingOptions.Baggage)
        |> ignore

        builder.Services
            .AddOptions<AppOptions.ConnectionStringsOptions>()
            .BindConfiguration("ConnectionStrings")
            .ValidateDataAnnotations()
            .ValidateOnStart()
        |> ignore

        builder.Services
            .AddOptions<AppOptions.WechatOptions>()
            .BindConfiguration("Wechat")
            .ValidateDataAnnotations()
            .ValidateOnStart()
        |> ignore

        builder.Services
            .AddOptions<AppOptions.S3Options>()
            .BindConfiguration("Oss")
            .ValidateDataAnnotations()
            .ValidateOnStart()
        |> ignore

        builder.Services
            .AddOptions<AppOptions.ObservabilityOptions>()
            .BindConfiguration("Observability")
            .ValidateDataAnnotations()
            .Validate(
                (fun options ->
                    [ options.ServiceName; options.OtlpEndpoint; options.OtlpProtocol ]
                    |> List.forall (fun value -> not (String.IsNullOrWhiteSpace value))
                    || [ options.ServiceName; options.OtlpEndpoint; options.OtlpProtocol ]
                       |> List.forall String.IsNullOrWhiteSpace),
                "Observability must set ServiceName, OtlpEndpoint, and OtlpProtocol together, or leave all three empty to disable OTLP."
            )
            .ValidateOnStart()
        |> ignore

        builder.Services
            .AddOptions<AppOptions.AdminAccountOptions>()
            .BindConfiguration("AdminAccount")
            .ValidateDataAnnotations()
            .ValidateOnStart()
        |> ignore

        builder.Services
            .AddOptions<AppOptions.AdminPortalOptions>()
            .BindConfiguration("AdminPortal")
            .ValidateDataAnnotations()
            .Validate((fun options -> options.BasePath.StartsWith "/"), "AdminPortal:BasePath must start with '/'")
            .Validate((fun options -> options.BasePath <> "/"), "AdminPortal:BasePath must not resolve to '/'")
            .Validate(
                (fun options -> options.BasePath.Length = 1 || not (options.BasePath.EndsWith "/")),
                "AdminPortal:BasePath must not end with '/'"
            )
            .Validate(
                (fun options -> not (options.BasePath.Contains '\\')),
                "AdminPortal:BasePath must use '/' separators"
            )
            .ValidateOnStart()
        |> ignore

        builder.Services
            .AddOptions<AppOptions.LlmOptions>()
            .BindConfiguration("Llm")
            .ValidateDataAnnotations()
            .ValidateOnStart()
        |> ignore

        builder.Services.AddDataProtection() |> ignore
        builder.Services.AddAntiforgery() |> ignore

        builder.Services.AddHttpClient "wechat-auth" |> ignore

        builder.Services.AddMemoryCache() |> ignore

        builder.Services
            .AddSingleton<Storage.IStorageBootstrapper, Storage.S3StorageBootstrapper>()
            .AddSingleton<Storage.IImageStorage, Storage.S3ImageStorage>()
        |> ignore

        builder.Services
            .AddChatClient(fun serviceProvider ->
                let llmOptions =
                    serviceProvider.GetRequiredService<IOptions<AppOptions.LlmOptions>>().Value

                let clientOptions = OpenAIClientOptions(Endpoint = Uri llmOptions.BaseUrl)

                let providerClient =
                    ChatClient(llmOptions.Model, ApiKeyCredential llmOptions.ApiKey, clientOptions)

                OpenAIClientExtensions.AsIChatClient providerClient)
            .Use(fun inner serviceProvider ->
                let loggerFactory = serviceProvider.GetRequiredService<ILoggerFactory>()

                let telemetryClient =
                    new OpenTelemetryChatClient(
                        inner,
                        loggerFactory.CreateLogger<OpenTelemetryChatClient>(),
                        Observability.ActivitySourceName
                    )

                telemetryClient.EnableSensitiveData <- false
                telemetryClient :> IChatClient)
        |> ignore

        builder.Services.AddProblemDetails(fun options ->
            options.CustomizeProblemDetails <-
                fun ctx ->
                    let traceId =
                        match Activity.Current with
                        | null -> ctx.HttpContext.TraceIdentifier
                        | activity -> activity.TraceId.ToString()

                    ctx.ProblemDetails.Extensions["traceId"] <- traceId)
        |> ignore

        let observabilityOptions =
            builder.Configuration.GetSection("Observability").Get<AppOptions.ObservabilityOptions>()

        builder.Services.AddSingleton<NpgsqlDataSource>(fun serviceProvider ->
            let connectionOptions =
                serviceProvider.GetRequiredService<IOptions<AppOptions.ConnectionStringsOptions>>().Value

            let dataSourceBuilder = NpgsqlDataSourceBuilder connectionOptions.Postgres
            dataSourceBuilder.EnableDynamicJson() |> ignore
            dataSourceBuilder.Build())
        |> ignore

        builder.Services.AddSingleton<Observability.BusinessMetrics>() |> ignore

        let otlpConfiguration =
            if String.IsNullOrWhiteSpace observabilityOptions.OtlpEndpoint then
                None
            else
                Some(
                    Uri observabilityOptions.OtlpEndpoint,
                    match observabilityOptions.OtlpProtocol.Trim().ToLowerInvariant() with
                    | "grpc" -> OtlpExportProtocol.Grpc
                    | "http/protobuf" -> OtlpExportProtocol.HttpProtobuf
                    | protocol ->
                        failwith
                            $"Unsupported OTLP protocol '{protocol}'. Supported values are 'grpc' and 'http/protobuf'."
                )

        let configureOtlpExporter
            (endpoint: Uri)
            (protocol: OtlpExportProtocol)
            (headers: string)
            (options: OtlpExporterOptions)
            =
            options.Endpoint <- endpoint
            options.Protocol <- protocol

            if not (String.IsNullOrWhiteSpace headers) then
                options.Headers <- headers

        match otlpConfiguration with
        | Some(endpoint, protocol) ->
            builder.Logging.AddOpenTelemetry(fun logging ->
                observabilityOptions.ServiceName
                |> ResourceBuilder.CreateDefault().AddService
                |> logging.SetResourceBuilder
                |> ignore

                logging.IncludeScopes <- true
                logging.IncludeFormattedMessage <- true
                logging.ParseStateValues <- true

                logging.AddOtlpExporter(configureOtlpExporter endpoint protocol observabilityOptions.OtlpHeaders)
                |> ignore)
            |> ignore

            builder.Services
                .AddOpenTelemetry()
                .ConfigureResource(fun resource ->
                    resource.AddService(serviceName = observabilityOptions.ServiceName) |> ignore)
                .WithTracing(fun tracing ->
                    tracing
                        .AddSource(Observability.ActivitySourceName)
                        .AddEntityFrameworkCoreInstrumentation()
                        .AddAspNetCoreInstrumentation(fun options ->
                            options.RecordException <- true

                            options.Filter <-
                                Func<HttpContext, bool>(fun context ->
                                    not (shouldIgnoreTracingPath context.Request.Path)))
                        .AddHttpClientInstrumentation(fun options -> options.RecordException <- true)
                    |> ignore

                    tracing.AddOtlpExporter(configureOtlpExporter endpoint protocol observabilityOptions.OtlpHeaders)
                    |> ignore)
                .WithMetrics(fun metrics ->
                    metrics
                        .AddAspNetCoreInstrumentation()
                        .AddHttpClientInstrumentation()
                        .AddRuntimeInstrumentation()
                        .AddProcessInstrumentation()
                        .AddMeter("Microsoft.EntityFrameworkCore")
                        .AddMeter(Observability.MeterName)
                        .SetExemplarFilter(ExemplarFilterType.TraceBased)
                        .AddOtlpExporter(configureOtlpExporter endpoint protocol observabilityOptions.OtlpHeaders)
                    |> ignore)
            |> ignore
        | None -> ()

        let healthChecks = builder.Services.AddHealthChecks()

        healthChecks.AddCheck("self", (fun () -> HealthCheckResult.Healthy "service is running"), [ "live"; "ready" ])
        |> ignore

        healthChecks.AddCheck<DatabaseHealthCheck>("postgres", HealthStatus.Unhealthy, [ "ready"; "db" ])
        |> ignore

        builder.Services.AddValidation() |> ignore

        builder.Services.AddDbContext<AppDbContext>(fun serviceProvider options ->
            let dataSource = serviceProvider.GetRequiredService<NpgsqlDataSource>()

            options
                .UseNpgsql(dataSource, fun npgsql -> npgsql.MigrationsAssembly "Migrations" |> ignore)
                .UseSnakeCaseNamingConvention()
            |> ignore)
        |> ignore

        builder.Services
            .AddIdentity<AppUser, IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders()
        |> ignore

        builder.Services
            .AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .Configure<IOptions<AppOptions.AdminPortalOptions>>(fun options adminPortalOptionsAccessor ->
                let basePath = adminPortalOptionsAccessor.Value.BasePath |> PathString

                let loginPath = basePath.Add(PathString "/login")

                options.LoginPath <- loginPath
                options.AccessDeniedPath <- loginPath)
        |> ignore

        builder.Services.AddAuthentication().AddBearerToken IdentityConstants.BearerScheme
        |> ignore

        builder.Services.AddAuthorization(fun options ->
            options.DefaultPolicy <-
                AuthorizationPolicyBuilder(IdentityConstants.BearerScheme).RequireAuthenticatedUser().Build()

            options.AddPolicy(
                "AdminOnly",
                fun policy ->
                    policy
                        .AddAuthenticationSchemes(IdentityConstants.BearerScheme)
                        .RequireAuthenticatedUser()
                        .RequireRole
                        Auth.RoleNames.Admin
                    |> ignore
            )

            options.AddPolicy(
                "OpsAdminOnly",
                fun policy ->
                    policy
                        .AddAuthenticationSchemes(IdentityConstants.ApplicationScheme)
                        .RequireAuthenticatedUser()
                        .RequireRole
                        Auth.RoleNames.Admin
                    |> ignore
            ))
        |> ignore

        builder.Services.AddEndpointsApiExplorer() |> ignore

        builder.Services.AddSwaggerGen(fun options ->
            let bearerScheme =
                OpenApiSecurityScheme(
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    In = ParameterLocation.Header,
                    Name = "Authorization",
                    Description = "Use Bearer access token in the Authorization header."
                )

            options.AddSecurityDefinition(IdentityConstants.BearerScheme, bearerScheme)

            options.AddSecurityRequirement(fun document ->
                let requirement = OpenApiSecurityRequirement()

                requirement.Add(
                    OpenApiSecuritySchemeReference(IdentityConstants.BearerScheme, document, null),
                    ResizeArray<string>()
                )

                requirement))
        |> ignore

        let app = builder.Build()

        let adminPortalBasePath =
            app.Services.GetRequiredService<IOptions<AppOptions.AdminPortalOptions>>().Value.BasePath
            |> PathString

        if migrateOnly then
            runMigrations app |> fun work -> work.GetAwaiter().GetResult()
            0
        else
            seedIdentityRoles app |> fun work -> work.GetAwaiter().GetResult()
            seedAdminUser app |> fun work -> work.GetAwaiter().GetResult()
            ensureStorageReady app |> fun work -> work.GetAwaiter().GetResult()

            app.Logger.LogInformation("Service starting in {EnvironmentName}", app.Environment.EnvironmentName)

            match otlpConfiguration with
            | Some(endpoint, protocol) ->
                app.Logger.LogInformation(
                    "OTLP export enabled to {OtlpEndpoint} using {OtlpProtocol}",
                    endpoint,
                    protocol
                )
            | _ -> ()

            app.UseExceptionHandler() |> ignore

            if not (app.Environment.IsDevelopment()) then
                app.UseHttpsRedirection() |> ignore
            else
                app.UseSwagger() |> ignore
                app.UseSwaggerUI() |> ignore

            app.Use(fun (context: HttpContext) (next: RequestDelegate) ->
                task {
                    let startedAt = Stopwatch.StartNew()
                    do! next.Invoke context
                    startedAt.Stop()

                    let statusCode = context.Response.StatusCode
                    let path = context.Request.Path.Value
                    let method = context.Request.Method
                    let durationMs = startedAt.ElapsedMilliseconds

                    let shouldSkip =
                        String.Equals(path, "/favicon.ico", StringComparison.OrdinalIgnoreCase)
                        || String.Equals(path, "/health/live", StringComparison.OrdinalIgnoreCase)
                        || String.Equals(path, "/health/ready", StringComparison.OrdinalIgnoreCase)

                    if not shouldSkip then
                        if statusCode >= 500 then
                            app.Logger.LogError(
                                "Request failed. {Method} {Path} -> {StatusCode} in {DurationMs}ms",
                                method,
                                path,
                                statusCode,
                                durationMs
                            )
                        elif statusCode >= 400 then
                            app.Logger.LogError(
                                "Request failed. {Method} {Path} -> {StatusCode} in {DurationMs}ms",
                                method,
                                path,
                                statusCode,
                                durationMs
                            )
                        elif durationMs >= 2000L then
                            app.Logger.LogWarning(
                                "Slow request. {Method} {Path} -> {StatusCode} in {DurationMs}ms",
                                method,
                                path,
                                statusCode,
                                durationMs
                            )
                }
                :> Task)
            |> ignore

            app.UseAuthentication() |> ignore
            app.UseAuthorization() |> ignore
            app.UseAntiforgery() |> ignore

            app.Use(fun (context: HttpContext) (next: RequestDelegate) ->
                task {
                    let isSafeMethod =
                        HttpMethods.IsGet context.Request.Method
                        || HttpMethods.IsHead context.Request.Method
                        || HttpMethods.IsOptions context.Request.Method
                        || HttpMethods.IsTrace context.Request.Method

                    let requiresCsrfValidation =
                        context.Request.Path.StartsWithSegments adminPortalBasePath && not isSafeMethod

                    if requiresCsrfValidation then
                        let antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>()

                        try
                            do! antiforgery.ValidateRequestAsync context
                            do! next.Invoke context
                        with :? AntiforgeryValidationException ->
                            context.Response.StatusCode <- StatusCodes.Status400BadRequest
                            do! context.Response.WriteAsync "Invalid CSRF token."
                    else
                        do! next.Invoke context
                }
                :> Task)
            |> ignore

            app.MapGet(
                "/",
                Func<Ok<_>>(fun () ->
                    TypedResults.Ok
                        {| service = "Shuangleme Backend"
                           ok = true |})
            )
            |> ignore

            app.MapHealthChecks(
                "/health/live",
                HealthCheckOptions(
                    Predicate = Func<HealthCheckRegistration, bool>(fun check -> check.Tags |> Seq.contains "live")
                )
            )
            |> ignore

            app.MapHealthChecks(
                "/health/ready",
                HealthCheckOptions(
                    Predicate = Func<HealthCheckRegistration, bool>(fun check -> check.Tags |> Seq.contains "ready")
                )
            )
            |> ignore

            Auth.map app
            Profile.map app
            Joy.map app
            Analytics.map app
            Ai.map app
            Catalog.map app
            Storage.map app
            Posts.map app
            TestBank.map app
            AdminPortal.map adminPortalBasePath app

            app.Run()
            0
