namespace Backend

open System
open System.ComponentModel.DataAnnotations
open System.IO
open System.Net
open System.Reflection
open System.Security.Claims
open System.Threading
open System.Threading.Tasks
open Amazon.Runtime
open Amazon.S3
open Amazon.S3.Model
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.AspNetCore.Http.HttpResults
open Microsoft.AspNetCore.Identity
open Microsoft.Extensions.Logging
open Microsoft.Extensions.Options

module Storage =
    type private UploadImageResult<'T> = Results<Ok<'T>, BadRequest<string>, ProblemHttpResult>

    [<CLIMutable>]
    type UploadImageRequest =
        { File: IFormFile }

        interface IValidatableObject with
            member this.Validate _ =
                seq {
                    if isNull this.File then
                        yield ValidationResult("file is required", [ nameof this.File ])
                }

        static member BindAsync(httpContext: HttpContext, _parameter: ParameterInfo) =
            ValueTask<UploadImageRequest>(
                task {
                    if not httpContext.Request.HasFormContentType then
                        raise (BadHttpRequestException "content-type must be multipart/form-data")

                    let! form = httpContext.Request.ReadFormAsync httpContext.RequestAborted
                    return { File = form.Files.GetFile "file" }
                }
            )

    type IStorageBootstrapper =
        abstract member EnsureBucketAsync: cancellationToken: CancellationToken -> Task

    type IImageStorage =
        abstract member UploadImageAsync:
            userId: Guid * file: IFormFile * cancellationToken: CancellationToken -> Task<string>

    type S3StorageBootstrapper(optionsAccessor: IOptions<AppOptions.S3Options>, logger: ILogger<S3StorageBootstrapper>)
        =
        let options = optionsAccessor.Value
        let endpoint = options.Endpoint
        let bucket = options.Bucket
        let accessKey = options.AccessKey
        let secretKey = options.SecretKey
        let region = options.Region

        let createS3Client () =
            let config = AmazonS3Config(ServiceURL = endpoint, ForcePathStyle = true)
            config.AuthenticationRegion <- region

            let credentials = BasicAWSCredentials(accessKey, secretKey)

            new AmazonS3Client(credentials, config)

        let publicReadPolicy =
            $"{{\"Version\":\"2012-10-17\",\"Statement\":[{{\"Sid\":\"AllowPublicRead\",\"Effect\":\"Allow\",\"Principal\":\"*\",\"Action\":[\"s3:GetObject\"],\"Resource\":[\"arn:aws:s3:::{bucket}/*\"]}}]}}"

        let applyPublicReadPolicyAsync (client: AmazonS3Client) (cancellationToken: CancellationToken) =
            task {
                let request = PutBucketPolicyRequest(BucketName = bucket, Policy = publicReadPolicy)
                let! _ = client.PutBucketPolicyAsync(request, cancellationToken)
                logger.LogInformation("Applied public read policy to bucket: {Bucket}", bucket)
            }

        interface IStorageBootstrapper with
            member _.EnsureBucketAsync(cancellationToken: CancellationToken) =
                task {
                    use client = createS3Client ()

                    let! exists =
                        task {
                            try
                                let request = HeadBucketRequest(BucketName = bucket)
                                let! _ = client.HeadBucketAsync(request, cancellationToken)
                                return true
                            with :? AmazonS3Exception as ex when ex.StatusCode = HttpStatusCode.NotFound ->
                                return false
                        }

                    if exists then
                        logger.LogInformation("S3 bucket already exists: {Bucket}", bucket)
                    else
                        logger.LogInformation("S3 bucket does not exist, creating: {Bucket}", bucket)

                        let request = PutBucketRequest(BucketName = bucket)
                        let! _ = client.PutBucketAsync(request, cancellationToken)

                        logger.LogInformation("S3 bucket created: {Bucket}", bucket)

                    do! applyPublicReadPolicyAsync client cancellationToken
                }

    type S3ImageStorage(optionsAccessor: IOptions<AppOptions.S3Options>) =
        let options = optionsAccessor.Value
        let endpoint = options.Endpoint
        let publicEndpoint = options.PublicEndpoint
        let bucket = options.Bucket
        let accessKey = options.AccessKey
        let secretKey = options.SecretKey
        let region = options.Region

        let keyPrefix = "images/"

        let maxImageSizeMb = options.MaxImageSizeMb

        let maxImageSizeBytes = int64 maxImageSizeMb * 1024L * 1024L

        let allowedContentTypes =
            Set.ofArray [| "image/jpeg"; "image/jpg"; "image/png"; "image/webp"; "image/gif" |]

        let resolveExtension (contentType: string) (fileName: string) =
            let fromContentType =
                match contentType with
                | "image/jpeg"
                | "image/jpg" -> ".jpg"
                | "image/png" -> ".png"
                | "image/webp" -> ".webp"
                | "image/gif" -> ".gif"
                | _ -> ""

            if fromContentType <> "" then
                fromContentType
            else
                let ext = Path.GetExtension fileName

                if String.IsNullOrWhiteSpace ext then
                    ".bin"
                else
                    ext.ToLowerInvariant()

        let buildObjectKey (userId: Guid) (contentType: string) (fileName: string) =
            let now = DateTimeOffset.UtcNow
            let datePart = now.ToString "yyyy/MM/dd"
            let ext = resolveExtension contentType fileName
            $"{keyPrefix}{datePart}/{userId:N}/{Guid.NewGuid():N}{ext}"

        let buildPublicUrl (key: string) = $"{publicEndpoint}/{bucket}/{key}"

        let createS3Client () =
            let config = AmazonS3Config(ServiceURL = endpoint, ForcePathStyle = true)
            config.AuthenticationRegion <- region

            let credentials = BasicAWSCredentials(accessKey, secretKey)

            new AmazonS3Client(credentials, config)

        interface IImageStorage with
            member _.UploadImageAsync(userId: Guid, file: IFormFile, cancellationToken: CancellationToken) =
                task {
                    if isNull file then
                        invalidArg (nameof file) "file is required"

                    if file.Length <= 0L then
                        invalidArg (nameof file) "file is empty"

                    if file.Length > maxImageSizeBytes then
                        invalidArg (nameof file) $"file size must be <= {maxImageSizeMb}MB"

                    let contentType = if isNull file.ContentType then "" else file.ContentType

                    if not (allowedContentTypes.Contains contentType) then
                        invalidArg (nameof file) "file must be jpeg/png/webp/gif"

                    let objectKey = buildObjectKey userId contentType file.FileName
                    use stream = file.OpenReadStream()
                    use client = createS3Client ()

                    let request =
                        PutObjectRequest(
                            BucketName = bucket,
                            Key = objectKey,
                            InputStream = stream,
                            ContentType = contentType
                        )

                    let! _ = client.PutObjectAsync(request, cancellationToken)
                    return buildPublicUrl objectKey
                }

    let map (app: WebApplication) =
        let storage =
            app.MapGroup "/storage" |> EndpointValidation.enableDataAnnotationsValidation

        let logger = app.Logger

        storage.RequireAuthorization() |> ignore

        storage.MapPost(
            "/images",
            Func<
                UploadImageRequest,
                ClaimsPrincipal,
                UserManager<AppUser>,
                IImageStorage,
                HttpContext,
                Task<UploadImageResult<_>>
             >
                (fun request principal userManager imageStorage httpContext ->
                    task {
                        let userId = userManager.GetUserId principal |> Guid.Parse

                        try
                            let! url = imageStorage.UploadImageAsync(userId, request.File, httpContext.RequestAborted)

                            return UploadImageResult<_>.op_Implicit (TypedResults.Ok {| url = url |})
                        with
                        | :? ArgumentException as ex ->
                            logger.LogError(ex, "Image upload request validation failed for user {UserId}", userId)

                            return UploadImageResult<_>.op_Implicit (TypedResults.BadRequest ex.Message)
                        | ex ->
                            logger.LogError(ex, "Image upload failed for user {UserId}", userId)

                            return
                                UploadImageResult<_>
                                    .op_Implicit (
                                        TypedResults.Problem(
                                            statusCode = StatusCodes.Status500InternalServerError,
                                            title = "failed to upload image"
                                        )
                                    )
                    })
        )
        |> ignore
