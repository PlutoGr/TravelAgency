using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using TravelAgency.Media.API.Controllers;
using TravelAgency.Media.Application.Exceptions;
using TravelAgency.Media.Application.Features.Upload;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Application.Services;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;
using TravelAgency.Media.Domain.Enums;
using TravelAgency.Media.Domain.Interfaces;
using TravelAgency.Media.Infrastructure.Persistence;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Media.IntegrationTests.MediaController;

public class ChatAttachmentTests : IClassFixture<CustomWebApplicationFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const long MaxBytes = MediaPurposes.ChatAttachmentMaxFileSizeBytes;

    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public ChatAttachmentTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _factory.EnsureDatabaseCreated();
        ResetState();
    }

    private void ResetState()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        db.Database.ExecuteSqlRaw("DELETE FROM \"MediaFileThumbnails\";");
        db.Database.ExecuteSqlRaw("DELETE FROM \"MediaFiles\";");
        ResetAntivirus();
        ResetAccounts();
        ResetOrientedDimensions();
        ResetChatAttachments();
        _factory.Clock.UtcNow = new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);
    }

    [Fact]
    public async Task Tk01_ClientUploadWithoutClientId_GoesToQuarantineAsPending()
    {
        var clientId = Guid.NewGuid();
        var uploaded = await UploadAsync(clientId, AppRoles.Client, Pdf(), "a.pdf", "application/pdf");

        uploaded.StatusCode.Should().Be(HttpStatusCode.Created);
        var file = await LoadAsync(await ReadId(uploaded));
        file.Purpose.Should().Be(MediaPurposes.ChatAttachment);
        file.StorageKey.Should().StartWith("quarantine/");
        file.ScanStatus.Should().Be(ScanStatuses.Pending);
        file.ChatClientId.Should().Be(clientId);
        file.IsPublic.Should().BeFalse();
        file.OwnerId.Should().Be(clientId.ToString());
        file.ChatAsFile.Should().BeFalse();
    }

    [Fact]
    public async Task ChatUpload_AsFile_StoresFlag_AndScanStillCleansJpeg()
    {
        var clientId = Guid.NewGuid();
        var uploaded = await UploadRawAsync(
            clientId,
            AppRoles.Client,
            Jpeg(),
            "исходник.jpg",
            "image/jpeg",
            "/media/upload?purpose=chat-attachment&asFile=true");

        uploaded.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = await ReadId(uploaded);
        var pending = await LoadAsync(id);
        pending.ChatAsFile.Should().BeTrue();
        pending.ScanStatus.Should().Be(ScanStatuses.Pending);

        await ScanAsync();
        var clean = await LoadAsync(id);
        clean.ScanStatus.Should().Be(ScanStatuses.Clean);
        clean.ChatAsFile.Should().BeTrue();
        clean.SizeBytes.Should().Be(Jpeg().Length);
    }

    [Fact]
    public async Task Tk02_ManagerUpload_StoresNamedChatClient()
    {
        var managerId = Guid.NewGuid();
        var clientId = Guid.NewGuid();

        var uploaded = await UploadAsync(
            managerId,
            AppRoles.Manager,
            Pdf(),
            "a.pdf",
            "application/pdf",
            clientId);

        uploaded.StatusCode.Should().Be(HttpStatusCode.Created);
        var file = await LoadAsync(await ReadId(uploaded));
        file.ChatClientId.Should().Be(clientId);
        file.OwnerId.Should().Be(managerId.ToString());
        file.ScanStatus.Should().Be(ScanStatuses.Pending);
    }

    [Fact]
    public async Task Tk03_ClientCannotUploadForSomeoneElse()
    {
        var before = await CountAsync();
        var uploaded = await UploadAsync(Guid.NewGuid(), AppRoles.Client, Pdf(), "a.pdf", "application/pdf", Guid.NewGuid());

        uploaded.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CountAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Tk04_StaffMustNameAClient_AndIdentityDownDoesNotSave()
    {
        var managerId = Guid.NewGuid();
        var before = await CountAsync();

        var missing = await UploadAsync(managerId, AppRoles.Manager, Pdf(), "a.pdf", "application/pdf");
        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        _factory.Accounts.FindAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new UserAccount(Guid.NewGuid(), AppRoles.Manager));
        var notClient = await UploadAsync(managerId, AppRoles.Manager, Pdf(), "a.pdf", "application/pdf", Guid.NewGuid());
        notClient.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        _factory.Accounts.FindAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns<Task<UserAccount?>>(_ => throw new UserDirectoryUnavailableException("down"));
        var down = await UploadAsync(managerId, AppRoles.Manager, Pdf(), "a.pdf", "application/pdf", Guid.NewGuid());
        down.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        (await CountAsync()).Should().Be(before);
        ResetAccounts();
    }

    [Fact]
    public async Task Tk05_AnyTypeUpTo25Mb_EmptyAndOversizeRejected()
    {
        var clientId = Guid.NewGuid();
        var samples = new (byte[] Bytes, string Name, string Type)[]
        {
            (new byte[] { 0x50, 0x4B, 0x03, 0x04 }, "a.zip", "application/zip"),
            (new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14 }, "a.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
            ("hello"u8.ToArray(), "a.txt", "text/plain"),
            (new byte[] { 0x4D, 0x5A, 0x00, 0x00 }, "a.exe", "application/octet-stream"),
            ("<html></html>"u8.ToArray(), "a.html", "text/html"),
            ("<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8.ToArray(), "a.svg", "image/svg+xml"),
            (Jpeg(), "a.jpg", "image/jpeg")
        };

        foreach (var sample in samples)
        {
            var response = await UploadAsync(clientId, AppRoles.Client, sample.Bytes, sample.Name, sample.Type);
            response.StatusCode.Should().Be(HttpStatusCode.Created, sample.Name);
        }

        var exact = await UploadAsync(clientId, AppRoles.Client, new byte[MaxBytes], "exact.bin", "application/octet-stream");
        exact.StatusCode.Should().Be(HttpStatusCode.Created);

        var before = await CountAsync();
        var over = await UploadAsync(clientId, AppRoles.Client, new byte[MaxBytes + 1], "over.bin", "application/octet-stream");
        var empty = await UploadAsync(clientId, AppRoles.Client, [], "empty.bin", "application/octet-stream");
        over.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        empty.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var longName = await UploadAsync(clientId, AppRoles.Client, Pdf(), new string('a', 256) + ".pdf", "application/pdf");
        var longType = await UploadAsync(clientId, AppRoles.Client, Pdf(), "a.pdf", "application/" + new string('a', 120));
        longName.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        longType.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CountAsync()).Should().Be(before);
    }

    [Fact]
    public async Task Tk06_QuarantineIsPrivate()
    {
        var clientId = Guid.NewGuid();
        var uploaded = await UploadAsync(clientId, AppRoles.Client, Pdf(), "a.pdf", "application/pdf");
        var id = await ReadId(uploaded);
        var file = await LoadAsync(id);

        file.StorageKey.Should().StartWith("quarantine/");
        file.IsPublic.Should().BeFalse();

        var token = JwtTokenHelper.GenerateToken(clientId.ToString(), AppRoles.Client);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/media/files/{id}/w200");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var preview = await _client.SendAsync(request);
        preview.StatusCode.Should().Be(HttpStatusCode.NotFound);

        using var presign = new HttpRequestMessage(HttpMethod.Post, "/media/presign");
        presign.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        presign.Content = JsonContent.Create(new { mediaId = id });
        var signed = await _client.SendAsync(presign);
        signed.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Tk07_ThirtyPerSlidingHour_OtherPurposesDoNotCount()
    {
        var clientId = Guid.NewGuid();
        _factory.Clock.UtcNow = new DateTimeOffset(2026, 4, 2, 9, 0, 0, TimeSpan.Zero);

        var general = await UploadRawAsync(clientId, AppRoles.Client, Pdf(), "note.pdf", "application/pdf", "/media/upload");
        general.StatusCode.Should().Be(HttpStatusCode.Created);

        for (var i = 0; i < 30; i++)
        {
            var ok = await UploadAsync(clientId, AppRoles.Client, Pdf(), $"f{i}.pdf", "application/pdf");
            ok.StatusCode.Should().Be(HttpStatusCode.Created, $"upload {i}");
        }

        var before = await CountAsync();
        var blocked = await UploadAsync(clientId, AppRoles.Client, Pdf(), "extra.pdf", "application/pdf");
        blocked.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await CountAsync()).Should().Be(before);

        _factory.Clock.UtcNow = _factory.Clock.UtcNow.AddHours(1);
        var again = await UploadAsync(clientId, AppRoles.Client, Pdf(), "later.pdf", "application/pdf");
        again.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Tk08_CleanScan_MovesFile_AndRebuildsImagePreview()
    {
        var clientId = Guid.NewGuid();
        var images = new (byte[] Bytes, string Name, string Type)[]
        {
            (Jpeg(), "a.jpg", "image/jpeg"),
            (Png(), "a.png", "image/png"),
            (Webp(), "a.webp", "image/webp"),
            (Gif(), "a.gif", "image/gif")
        };

        foreach (var image in images)
        {
            var uploaded = await UploadAsync(clientId, AppRoles.Client, image.Bytes, image.Name, image.Type);
            var id = await ReadId(uploaded);
            var quarantine = (await LoadAsync(id)).StorageKey;

            await ScanAsync();

            var file = await LoadAsync(id);
            file.ScanStatus.Should().Be(ScanStatuses.Clean, image.Name);
            file.StorageKey.Should().NotStartWith("quarantine/");
            file.Thumbnails.Should().Contain(thumb => thumb.SizeCode == MediaPurposes.ChatPreviewSize);
            file.Thumbnails.Should().Contain(thumb => thumb.SizeCode == MediaPurposes.ChatPreviewLargeSize);
            await _factory.StorageService.Received().DeleteAsync(quarantine, Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task Tk09_InfectedScan_BlocksAndDeletesBytes()
    {
        var clientId = Guid.NewGuid();
        _factory.Antivirus.ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(new AntivirusScanResult(AntivirusVerdict.Infected, "EICAR"));

        var uploaded = await UploadAsync(clientId, AppRoles.Client, Pdf(), "bad.pdf", "application/pdf");
        var id = await ReadId(uploaded);
        var quarantine = (await LoadAsync(id)).StorageKey;

        await ScanAsync();

        var file = await LoadAsync(id);
        file.ScanStatus.Should().Be(ScanStatuses.Blocked);
        file.OriginalFileName.Should().Be("bad.pdf");
        file.SizeBytes.Should().Be(Pdf().Length);
        await _factory.StorageService.Received().DeleteAsync(quarantine, Arg.Any<CancellationToken>());
        ResetAntivirus();
    }

    [Fact]
    public async Task Tk10_AntivirusFailure_StaysPendingUntilPauseElapses()
    {
        var clientId = Guid.NewGuid();
        var calls = 0;
        _factory.Clock.UtcNow = new DateTimeOffset(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
        _factory.Antivirus.ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                calls++;
                return new AntivirusScanResult(AntivirusVerdict.Unavailable, null);
            });

        var uploaded = await UploadAsync(clientId, AppRoles.Client, Pdf(), "wait.pdf", "application/pdf");
        var id = await ReadId(uploaded);

        await ScanAsync();
        var pending = await LoadAsync(id);
        pending.ScanStatus.Should().Be(ScanStatuses.Pending);
        pending.ScanAttemptCount.Should().Be(1);
        calls.Should().Be(1);

        await ScanAsync();
        (await LoadAsync(id)).ScanAttemptCount.Should().Be(1);
        calls.Should().Be(1);

        var denied = await SendAsync(HttpMethod.Get, $"/media/{id}", clientId, AppRoles.Client);
        denied.StatusCode.Should().Be(HttpStatusCode.Conflict);

        _factory.Clock.UtcNow = _factory.Clock.UtcNow.AddMinutes(1);
        _factory.Antivirus.ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                calls++;
                return new AntivirusScanResult(AntivirusVerdict.Clean, null);
            });
        await ScanAsync();

        (await LoadAsync(id)).ScanStatus.Should().Be(ScanStatuses.Clean);
        calls.Should().Be(2);
        ResetAntivirus();
    }

    [Fact]
    public async Task Tk11_ParallelPasses_ScanTheFileOnce()
    {
        var clientId = Guid.NewGuid();
        var calls = 0;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _factory.Antivirus.ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                Interlocked.Increment(ref calls);
                started.TrySetResult();
                await release.Task;
                return new AntivirusScanResult(AntivirusVerdict.Clean, null);
            });

        var uploaded = await UploadAsync(clientId, AppRoles.Client, Pdf(), "once.pdf", "application/pdf");
        var id = await ReadId(uploaded);

        _factory.Claims.Arm();
        var first = ScanInOwnScopeAsync();
        var second = ScanInOwnScopeAsync();
        await _factory.Claims.WaitUntilBothAreClaimingAsync();
        _factory.Claims.ReleaseClaims();
        await Task.WhenAll(started.Task, _factory.Claims.WaitAsync(2));
        calls.Should().Be(1);

        release.TrySetResult();
        await Task.WhenAll(first, second);

        calls.Should().Be(1);
        (await LoadAsync(id)).ScanStatus.Should().Be(ScanStatuses.Clean);
        ResetAntivirus();
    }

    [Fact]
    public async Task Tk12_PendingFile_IsNotDownloaded()
    {
        var managerId = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        var uploaded = await UploadAsync(managerId, AppRoles.Manager, Pdf(), "a.pdf", "application/pdf", clientId);
        var id = await ReadId(uploaded);

        foreach (var caller in Callers(managerId, clientId))
        {
            var response = await SendAsync(HttpMethod.Get, $"/media/{id}", caller.Id, caller.Role);
            response.StatusCode.Should().Be(HttpStatusCode.Conflict, caller.Role);
            response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        }
    }

    [Fact]
    public async Task Tk13_BlockedFileAndPreview_AreRefused()
    {
        var managerId = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        _factory.Antivirus.ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(new AntivirusScanResult(AntivirusVerdict.Infected, "EICAR"));
        var uploaded = await UploadAsync(managerId, AppRoles.Manager, Jpeg(), "a.jpg", "image/jpeg", clientId);
        var id = await ReadId(uploaded);
        await ScanAsync();
        ResetAntivirus();

        foreach (var caller in Callers(managerId, clientId))
        {
            var file = await SendAsync(HttpMethod.Get, $"/media/{id}", caller.Id, caller.Role);
            var preview = await SendAsync(HttpMethod.Get, $"/media/{id}/preview", caller.Id, caller.Role);
            file.StatusCode.Should().Be(HttpStatusCode.Conflict, caller.Role);
            preview.StatusCode.Should().Be(HttpStatusCode.NotFound, caller.Role);
        }
    }

    [Fact]
    public async Task Tk14_CleanPdf_DownloadsAsAttachment()
    {
        var clientId = Guid.NewGuid();
        var id = await CleanFileAsync(clientId, clientId, AppRoles.Client, Pdf(), "отчёт.pdf", "application/pdf");

        var response = await SendAsync(HttpMethod.Get, $"/media/{id}", clientId, AppRoles.Client);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be(AttachmentContentDisposition.OctetStream);
        Disposition(response).Should().Contain("attachment;");
        Disposition(response).Should().Contain("filename*=UTF-8''");
        Header(response, "X-Content-Type-Options").Should().Be("nosniff");
        Header(response, "Content-Security-Policy").Should().Be("sandbox");
        Cache(response).Should().Contain("private").And.Contain("no-store");
    }

    [Fact]
    public async Task Tk15_HtmlAndExe_DownloadAsOctetStreamAttachment()
    {
        var clientId = Guid.NewGuid();
        var html = await CleanFileAsync(clientId, clientId, AppRoles.Client, "<html><script>1</script></html>"u8.ToArray(), "note.txt", "text/plain");
        var exe = await CleanFileAsync(clientId, clientId, AppRoles.Client, new byte[] { 0x4D, 0x5A, 0x90, 0x00 }, "run.pdf", "application/pdf");

        foreach (var id in new[] { html, exe })
        {
            var response = await SendAsync(HttpMethod.Get, $"/media/{id}", clientId, AppRoles.Client);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            response.Content.Headers.ContentType?.MediaType.Should().Be("application/octet-stream");
            Disposition(response).Should().Contain("attachment;");
        }
    }

    [Fact]
    public async Task Tk16_CleanJpeg_OriginalIsAttachment_PreviewIsRebuiltImage()
    {
        var clientId = Guid.NewGuid();
        var id = await CleanFileAsync(clientId, clientId, AppRoles.Client, Jpeg(), "photo.jpg", "image/jpeg");

        var original = await SendAsync(HttpMethod.Get, $"/media/{id}", clientId, AppRoles.Client);
        original.StatusCode.Should().Be(HttpStatusCode.OK);
        original.Content.Headers.ContentType?.MediaType.Should().Be("image/jpeg");
        Disposition(original).Should().Contain("attachment;");

        var preview = await SendAsync(HttpMethod.Get, $"/media/{id}/preview", clientId, AppRoles.Client);
        preview.StatusCode.Should().Be(HttpStatusCode.OK);
        preview.Content.Headers.ContentType?.MediaType.Should().Be("image/jpeg");
        Disposition(preview).Should().NotContain("attachment");
        (await preview.Content.ReadAsByteArrayAsync()).Should().NotBeEmpty();
    }

    [Fact]
    public async Task WideCleanJpeg_BuildsLargePreview_AndServesItWithFeedAccess()
    {
        var managerId = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        var id = await CleanFileAsync(managerId, clientId, AppRoles.Manager, Jpeg(), "photo.jpg", "image/jpeg");
        var file = await LoadAsync(id);
        file.Thumbnails.Should().Contain(thumb =>
            thumb.SizeCode == MediaPurposes.ChatPreviewSize && thumb.Width == 200);
        file.Thumbnails.Should().Contain(thumb =>
            thumb.SizeCode == MediaPurposes.ChatPreviewLargeSize && thumb.Width == 800);

        foreach (var caller in Callers(managerId, clientId))
        {
            var large = await SendAsync(
                HttpMethod.Get,
                $"/media/{id}/preview?size={MediaPurposes.ChatPreviewLargeSize}",
                caller.Id,
                caller.Role);
            large.StatusCode.Should().Be(HttpStatusCode.OK, caller.Role);
            large.Content.Headers.ContentType?.MediaType.Should().Be("image/jpeg");
            Disposition(large).Should().NotContain("attachment");
            Header(large, "X-Content-Type-Options").Should().Be("nosniff");
            Header(large, "Content-Security-Policy").Should().Be("sandbox");
            Cache(large).Should().Contain("private").And.Contain("no-store");
        }

        var other = await SendAsync(
            HttpMethod.Get,
            $"/media/{id}/preview?size={MediaPurposes.ChatPreviewLargeSize}",
            Guid.NewGuid(),
            AppRoles.Client);
        other.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var anonymous = await _client.GetAsync($"/media/{id}/preview?size={MediaPurposes.ChatPreviewLargeSize}");
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task NarrowOriginal_SkipsLargePreview()
    {
        _factory.ImageProcessingService
            .GetOrientedDimensionsAsync(Arg.Any<Stream>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new ImageDimensions(800, 600));

        var clientId = Guid.NewGuid();
        var id = await CleanFileAsync(clientId, clientId, AppRoles.Client, Jpeg(), "narrow.jpg", "image/jpeg");
        var file = await LoadAsync(id);
        file.Thumbnails.Should().ContainSingle(thumb => thumb.SizeCode == MediaPurposes.ChatPreviewSize);
        file.Thumbnails.Should().NotContain(thumb => thumb.SizeCode == MediaPurposes.ChatPreviewLargeSize);

        var feed = await SendAsync(HttpMethod.Get, $"/media/{id}/preview", clientId, AppRoles.Client);
        feed.StatusCode.Should().Be(HttpStatusCode.OK);

        var large = await SendAsync(
            HttpMethod.Get,
            $"/media/{id}/preview?size={MediaPurposes.ChatPreviewLargeSize}",
            clientId,
            AppRoles.Client);
        large.StatusCode.Should().Be(HttpStatusCode.OK);
        (await large.Content.ReadAsByteArrayAsync()).Should().NotBeEmpty();
    }

    [Fact]
    public async Task LegacyCleanJpeg_WithoutLargePreview_ServesFeedOnLargeRequest()
    {
        var clientId = Guid.NewGuid();
        var file = MediaFile.Create(
            "old.jpg",
            "image/jpeg",
            80,
            $"{clientId}/old.jpg",
            clientId.ToString(),
            MediaPurposes.ChatAttachment,
            width: 1200,
            height: 800,
            chatClientId: clientId,
            scanStatus: ScanStatuses.Clean);
        file.AddThumbnail($"{clientId}/old.jpg-preview-feed", 200, 133, MediaPurposes.ChatPreviewSize);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
            await repo.AddAsync(file);
            await repo.SaveChangesAsync();
        }

        var feed = await SendAsync(HttpMethod.Get, $"/media/{file.Id}/preview", clientId, AppRoles.Client);
        feed.StatusCode.Should().Be(HttpStatusCode.OK);

        var large = await SendAsync(
            HttpMethod.Get,
            $"/media/{file.Id}/preview?size={MediaPurposes.ChatPreviewLargeSize}",
            clientId,
            AppRoles.Client);
        large.StatusCode.Should().Be(HttpStatusCode.OK);
        large.Content.Headers.ContentType?.MediaType.Should().Be("image/jpeg");
        (await large.Content.ReadAsByteArrayAsync()).Should().NotBeEmpty();
    }

    [Fact]
    public async Task UnknownPreviewSize_IsNotFound()
    {
        var clientId = Guid.NewGuid();
        var id = await CleanFileAsync(clientId, clientId, AppRoles.Client, Jpeg(), "photo.jpg", "image/jpeg");

        var response = await SendAsync(HttpMethod.Get, $"/media/{id}/preview?size=w800", clientId, AppRoles.Client);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Delete_RemovesFeedAndLargePreview()
    {
        var clientId = Guid.NewGuid();
        var id = await CleanFileAsync(clientId, clientId, AppRoles.Client, Jpeg(), "photo.jpg", "image/jpeg");
        var file = await LoadAsync(id);
        var keys = file.Thumbnails.Select(thumb => thumb.StorageKey).ToArray();
        keys.Should().HaveCount(2);

        var deleted = await SendAsync(HttpMethod.Delete, $"/media/{id}", clientId, AppRoles.Client);
        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);

        await _factory.StorageService.Received().DeleteAsync(file.StorageKey, Arg.Any<CancellationToken>());
        foreach (var key in keys)
            await _factory.StorageService.Received().DeleteAsync(key, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cleanup_UnsentChatAttachment_AfterTtl_DeletesOriginalThumbsAndQuarantine()
    {
        var uploadedAt = new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);
        var file = await SeedChatFileAsync(
            uploadedAt,
            "owner/clean/photo.jpg",
            ScanStatuses.Clean,
            thumbnails:
            [
                ("owner/clean/photo.jpg-preview-feed", 200, 100, MediaPurposes.ChatPreviewSize),
                ("owner/clean/photo.jpg-preview-feed-lg", 800, 400, MediaPurposes.ChatPreviewLargeSize)
            ]);

        _factory.Clock.UtcNow = uploadedAt.AddHours(24);
        await CleanupAsync();

        var stored = await LoadAsync(file.Id);
        stored.Status.Should().Be(MediaFileStatus.Deleted);
        await _factory.StorageService.Received().DeleteAsync("owner/clean/photo.jpg", Arg.Any<CancellationToken>());
        await _factory.StorageService.Received().DeleteAsync("owner/clean/photo.jpg-preview-feed", Arg.Any<CancellationToken>());
        await _factory.StorageService.Received().DeleteAsync("owner/clean/photo.jpg-preview-feed-lg", Arg.Any<CancellationToken>());
        await _factory.StorageService.Received().DeleteAsync("quarantine/owner/clean/photo.jpg", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cleanup_RetryUnpurged_ReloadsTrackedRowsWithThumbnails()
    {
        var uploadedAt = new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);
        var first = await SeedDeletedUnpurgedChatFileAsync(
            uploadedAt,
            "owner/clean/left.jpg",
            [
                ("owner/clean/left.jpg-preview-feed", 200, 100, MediaPurposes.ChatPreviewSize),
                ("owner/clean/left.jpg-preview-feed-lg", 800, 400, MediaPurposes.ChatPreviewLargeSize)
            ]);
        var second = await SeedDeletedUnpurgedChatFileAsync(
            uploadedAt.AddMinutes(1),
            "owner/clean/right.jpg",
            [
                ("owner/clean/right.jpg-preview-feed", 200, 100, MediaPurposes.ChatPreviewSize)
            ]);

        _factory.Clock.UtcNow = uploadedAt.AddHours(24);
        await CleanupAsync();

        (await LoadAsync(first.Id)).StorageKey.Should().Be($"purged/{first.Id:N}");
        (await LoadAsync(second.Id)).StorageKey.Should().Be($"purged/{second.Id:N}");
        await _factory.StorageService.Received().DeleteAsync("owner/clean/left.jpg", Arg.Any<CancellationToken>());
        await _factory.StorageService.Received().DeleteAsync("owner/clean/left.jpg-preview-feed", Arg.Any<CancellationToken>());
        await _factory.StorageService.Received().DeleteAsync("owner/clean/left.jpg-preview-feed-lg", Arg.Any<CancellationToken>());
        await _factory.StorageService.Received().DeleteAsync("owner/clean/right.jpg", Arg.Any<CancellationToken>());
        await _factory.StorageService.Received().DeleteAsync("owner/clean/right.jpg-preview-feed", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cleanup_SentChatAttachment_IsKeptAfterTtl()
    {
        var uploadedAt = new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);
        var file = await SeedChatFileAsync(uploadedAt, "owner/clean/sent.jpg", ScanStatuses.Clean);
        _factory.ChatAttachments
            .ListReferencedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var ids = call.Arg<IReadOnlyCollection<Guid>>();
                return Task.FromResult<IReadOnlySet<Guid>>(ids.Contains(file.Id) ? new HashSet<Guid> { file.Id } : []);
            });

        _factory.Clock.UtcNow = uploadedAt.AddDays(3);
        await CleanupAsync();

        var stored = await LoadAsync(file.Id);
        stored.Status.Should().Be(MediaFileStatus.Active);
        stored.ChatAttached.Should().BeTrue();
        await _factory.StorageService.DidNotReceive().DeleteAsync(file.StorageKey, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cleanup_DraftYoungerThanTtl_IsKept()
    {
        var uploadedAt = new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);
        var file = await SeedChatFileAsync(uploadedAt, "quarantine/owner/draft.pdf", ScanStatuses.Pending);

        _factory.Clock.UtcNow = uploadedAt.AddHours(23);
        await CleanupAsync();

        (await LoadAsync(file.Id)).Status.Should().Be(MediaFileStatus.Active);
        await _factory.StorageService.DidNotReceive().DeleteAsync(file.StorageKey, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cleanup_OtherPurposes_AreNotTouched()
    {
        var uploadedAt = new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);
        var tour = await SeedFileAsync(MediaPurposes.TourImage, uploadedAt, "tour/cover.jpg");
        var avatar = await SeedFileAsync(MediaPurposes.Avatar, uploadedAt, "avatar/a256.jpg");
        var trip = await SeedFileAsync(MediaPurposes.TripPhoto, uploadedAt, "trip/photo.jpg");
        var general = await SeedFileAsync(MediaPurposes.General, uploadedAt, "general/file.pdf");

        _factory.Clock.UtcNow = uploadedAt.AddDays(2);
        await CleanupAsync();

        (await LoadAsync(tour.Id)).Status.Should().Be(MediaFileStatus.Active);
        (await LoadAsync(avatar.Id)).Status.Should().Be(MediaFileStatus.Active);
        (await LoadAsync(trip.Id)).Status.Should().Be(MediaFileStatus.Active);
        (await LoadAsync(general.Id)).Status.Should().Be(MediaFileStatus.Active);
    }

    [Fact]
    public async Task Cleanup_BoundOlderFiles_DoNotBlockUnsentDeletion()
    {
        var uploadedAt = new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);
        var referenced = new HashSet<Guid>();
        for (var i = 0; i < 32; i++)
        {
            var sent = await SeedChatFileAsync(
                uploadedAt.AddMinutes(i),
                $"quarantine/owner/sent-{i}.pdf",
                ScanStatuses.Pending);
            referenced.Add(sent.Id);
        }

        var unsent = await SeedChatFileAsync(
            uploadedAt.AddHours(1),
            "quarantine/owner/unsent.pdf",
            ScanStatuses.Pending);
        _factory.ChatAttachments
            .ListReferencedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var ids = call.Arg<IReadOnlyCollection<Guid>>();
                return Task.FromResult<IReadOnlySet<Guid>>(ids.Where(referenced.Contains).ToHashSet());
            });

        _factory.Clock.UtcNow = uploadedAt.AddDays(2);
        await CleanupAsync();

        (await LoadAsync(unsent.Id)).Status.Should().Be(MediaFileStatus.Deleted);
        foreach (var id in referenced)
            (await LoadAsync(id)).ChatAttached.Should().BeTrue();
    }

    [Fact]
    public async Task Cleanup_ChatUnavailable_DoesNotDelete()
    {
        var uploadedAt = new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);
        var file = await SeedChatFileAsync(uploadedAt, "quarantine/owner/hold.pdf", ScanStatuses.Pending);
        _factory.ChatAttachments
            .ListReferencedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlySet<Guid>>>(_ => throw new ChatDirectoryUnavailableException("Chat is unavailable."));

        _factory.Clock.UtcNow = uploadedAt.AddHours(24);
        await CleanupAsync();

        (await LoadAsync(file.Id)).Status.Should().Be(MediaFileStatus.Active);
    }

    [Fact]
    public async Task Delete_SentChatAttachment_Returns409()
    {
        var clientId = Guid.NewGuid();
        var id = await CleanFileAsync(clientId, clientId, AppRoles.Client, Pdf(), "sent.pdf", "application/pdf");
        _factory.ChatAttachments
            .ListReferencedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var ids = call.Arg<IReadOnlyCollection<Guid>>();
                return Task.FromResult<IReadOnlySet<Guid>>(ids.Contains(id) ? new HashSet<Guid> { id } : []);
            });

        var deleted = await SendAsync(HttpMethod.Delete, $"/media/{id}", clientId, AppRoles.Client);

        deleted.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await LoadAsync(id)).Status.Should().Be(MediaFileStatus.Active);
        using var problem = JsonDocument.Parse(await deleted.Content.ReadAsStringAsync());
        problem.RootElement.GetProperty("detail").GetString().Should().Contain("отправлен");
    }

    [Fact]
    public async Task Delete_UnsentChatDraft_Returns204()
    {
        var clientId = Guid.NewGuid();
        var id = await CleanFileAsync(clientId, clientId, AppRoles.Client, Pdf(), "draft.pdf", "application/pdf");

        var deleted = await SendAsync(HttpMethod.Delete, $"/media/{id}", clientId, AppRoles.Client);

        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await LoadAsync(id)).Status.Should().Be(MediaFileStatus.Deleted);
    }

    [Fact]
    public async Task Delete_ChatUnavailable_DoesNotDeleteChatAttachment()
    {
        var clientId = Guid.NewGuid();
        var id = await CleanFileAsync(clientId, clientId, AppRoles.Client, Pdf(), "hold.pdf", "application/pdf");
        _factory.ChatAttachments
            .ListReferencedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlySet<Guid>>>(_ => throw new ChatDirectoryUnavailableException("Chat is unavailable."));

        var deleted = await SendAsync(HttpMethod.Delete, $"/media/{id}", clientId, AppRoles.Client);

        deleted.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await LoadAsync(id)).Status.Should().Be(MediaFileStatus.Active);
    }

    [Fact]
    public async Task Cleanup_DeletedReferencedUnattached_DoesNotPurge()
    {
        var uploadedAt = new DateTimeOffset(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);
        var file = await SeedDeletedUnpurgedChatFileAsync(
            uploadedAt,
            "owner/clean/kept.jpg",
            [("owner/clean/kept.jpg-preview-feed", 200, 100, MediaPurposes.ChatPreviewSize)]);
        _factory.ChatAttachments
            .ListReferencedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var ids = call.Arg<IReadOnlyCollection<Guid>>();
                return Task.FromResult<IReadOnlySet<Guid>>(ids.Contains(file.Id) ? new HashSet<Guid> { file.Id } : []);
            });

        _factory.Clock.UtcNow = uploadedAt.AddHours(24);
        await CleanupAsync();

        var stored = await LoadAsync(file.Id);
        stored.Status.Should().Be(MediaFileStatus.Deleted);
        stored.StorageKey.Should().Be("owner/clean/kept.jpg");
        stored.ChatAttached.Should().BeFalse();
        await _factory.StorageService.DidNotReceive().DeleteAsync("owner/clean/kept.jpg", Arg.Any<CancellationToken>());
        await _factory.StorageService.DidNotReceive().DeleteAsync("owner/clean/kept.jpg-preview-feed", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PendingJpeg_LargePreview_IsNotFound()
    {
        var clientId = Guid.NewGuid();
        var uploaded = await UploadAsync(clientId, AppRoles.Client, Jpeg(), "photo.jpg", "image/jpeg");
        var id = await ReadId(uploaded);

        var large = await SendAsync(
            HttpMethod.Get,
            $"/media/{id}/preview?size={MediaPurposes.ChatPreviewLargeSize}",
            clientId,
            AppRoles.Client);
        large.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Tk17_SvgPreview_IsNotAnImage()
    {
        var clientId = Guid.NewGuid();
        var id = await CleanFileAsync(
            clientId,
            clientId,
            AppRoles.Client,
            "<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>"u8.ToArray(),
            "pic.svg",
            "image/svg+xml");

        var preview = await SendAsync(HttpMethod.Get, $"/media/{id}/preview", clientId, AppRoles.Client);
        preview.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DangerousExtension_SkipsPreview()
    {
        var clientId = Guid.NewGuid();
        var id = await CleanFileAsync(clientId, clientId, AppRoles.Client, Jpeg(), "page.html", "image/jpeg");

        var preview = await SendAsync(HttpMethod.Get, $"/media/{id}/preview", clientId, AppRoles.Client);
        preview.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var original = await SendAsync(HttpMethod.Get, $"/media/{id}", clientId, AppRoles.Client);
        original.StatusCode.Should().Be(HttpStatusCode.OK);
        original.Content.Headers.ContentType?.MediaType.Should().Be("application/octet-stream");
        Disposition(original).Should().Contain("attachment;");
    }

    [Fact]
    public async Task UnknownType_DownloadsAsOctetStream_AndPreviewIsMissing()
    {
        var clientId = Guid.NewGuid();
        var id = await CleanFileAsync(clientId, clientId, AppRoles.Client, "not-a-signature"u8.ToArray(), "notes.zip", "application/zip");

        var original = await SendAsync(HttpMethod.Get, $"/media/{id}", clientId, AppRoles.Client);
        original.StatusCode.Should().Be(HttpStatusCode.OK);
        original.Content.Headers.ContentType?.MediaType.Should().Be("application/octet-stream");
        Disposition(original).Should().Contain("attachment;");

        var preview = await SendAsync(HttpMethod.Get, $"/media/{id}/preview", clientId, AppRoles.Client);
        preview.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Status_MoreThan100Ids_Is400()
    {
        var clientId = Guid.NewGuid();
        var ids = string.Join("&ids=", Enumerable.Range(0, MediaFileStatusController.MaxIds + 1).Select(_ => Guid.NewGuid()));
        var response = await SendAsync(HttpMethod.Get, $"/media/files/status?ids={ids}", clientId, AppRoles.Client);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Tk19_ChatClientStaffAndUploader_CanDownloadCleanFile()
    {
        var managerId = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        var otherManager = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var id = await CleanFileAsync(managerId, clientId, AppRoles.Manager, Pdf(), "a.pdf", "application/pdf");

        foreach (var caller in new[]
        {
            (clientId, AppRoles.Client),
            (otherManager, AppRoles.Manager),
            (adminId, AppRoles.Admin),
            (managerId, AppRoles.Manager)
        })
        {
            var response = await SendAsync(HttpMethod.Get, $"/media/{id}", caller.Item1, caller.Item2);
            response.StatusCode.Should().Be(HttpStatusCode.OK, caller.Item2);
        }
    }

    [Fact]
    public async Task Tk20_OtherClientMatchesMissingFile_AnonymousIs401()
    {
        var managerId = Guid.NewGuid();
        var clientId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var id = await CleanFileAsync(managerId, clientId, AppRoles.Manager, Pdf(), "a.pdf", "application/pdf");
        var missingId = Guid.NewGuid();

        var denied = await SendAsync(HttpMethod.Get, $"/media/{id}", otherId, AppRoles.Client);
        var missing = await SendAsync(HttpMethod.Get, $"/media/{missingId}", otherId, AppRoles.Client);
        denied.StatusCode.Should().Be(HttpStatusCode.NotFound);
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        Canonical(await denied.Content.ReadAsStringAsync(), id)
            .Should().Be(Canonical(await missing.Content.ReadAsStringAsync(), missingId));

        var anonymous = await _client.GetAsync($"/media/{id}");
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Tk21_GeneralFileAccess_IsUnchanged()
    {
        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var manager = Guid.NewGuid();
        var uploaded = await UploadRawAsync(owner, AppRoles.Client, Pdf(), "booking.pdf", "application/pdf", "/media/upload");
        uploaded.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = await ReadId(uploaded);
        var missingId = Guid.NewGuid();

        (await SendAsync(HttpMethod.Get, $"/media/{id}", owner, AppRoles.Client)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SendAsync(HttpMethod.Get, $"/media/{id}", manager, AppRoles.Manager)).StatusCode.Should().Be(HttpStatusCode.OK);
        var denied = await SendAsync(HttpMethod.Get, $"/media/{id}", other, AppRoles.Client);
        var missing = await SendAsync(HttpMethod.Get, $"/media/{missingId}", other, AppRoles.Client);
        denied.StatusCode.Should().Be(HttpStatusCode.NotFound);
        Canonical(await denied.Content.ReadAsStringAsync(), id)
            .Should().Be(Canonical(await missing.Content.ReadAsStringAsync(), missingId));
    }

    [Fact]
    public async Task Tk22_StatusListsOnlyVisibleFiles_AndSkipsUnknown()
    {
        var clientId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var clean = await CleanFileAsync(clientId, clientId, AppRoles.Client, Pdf(), "c.pdf", "application/pdf");
        _factory.Antivirus.ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(new AntivirusScanResult(AntivirusVerdict.Infected, "EICAR"));
        var blockedId = await ReadId(await UploadAsync(clientId, AppRoles.Client, Pdf(), "b.pdf", "application/pdf"));
        await ScanAsync();
        ResetAntivirus();
        var pending = await ReadId(await UploadAsync(clientId, AppRoles.Client, Pdf(), "p.pdf", "application/pdf"));

        var deleted = MediaFile.Create("gone.pdf", "application/pdf", 4, "k", clientId.ToString(), MediaPurposes.General);
        deleted.MarkAsDeleted();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
            await repo.AddAsync(deleted);
            await repo.SaveChangesAsync();
        }

        var unknown = Guid.NewGuid();
        var query = $"/media/files/status?ids={pending}&ids={clean}&ids={blockedId}&ids={deleted.Id}&ids={unknown}";

        var own = await ReadStatus(await SendAsync(HttpMethod.Get, query, clientId, AppRoles.Client));
        var staff = await ReadStatus(await SendAsync(HttpMethod.Get, query, managerId, AppRoles.Manager));
        own.Select(item => item.Id).Should().Equal(pending, clean, blockedId, deleted.Id);
        staff.Select(item => item.Id).Should().BeEquivalentTo(own.Select(item => item.Id));
        own.Single(item => item.Id == pending).ScanStatus.Should().Be(ScanStatuses.Pending);
        own.Single(item => item.Id == clean).ScanStatus.Should().Be(ScanStatuses.Clean);
        own.Single(item => item.Id == blockedId).ScanStatus.Should().Be(ScanStatuses.Blocked);
        own.Single(item => item.Id == deleted.Id).ScanStatus.Should().Be(ScanStatuses.Unavailable);

        var foreign = await ReadStatus(await SendAsync(HttpMethod.Get, query, otherId, AppRoles.Client));
        foreign.Should().BeEmpty();

        var anonymous = await _client.GetAsync(query);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private async Task<Guid> CleanFileAsync(
        Guid uploaderId,
        Guid chatClientId,
        string uploaderRole,
        byte[] bytes,
        string name,
        string type)
    {
        var uploaded = uploaderRole == AppRoles.Client
            ? await UploadAsync(uploaderId, uploaderRole, bytes, name, type)
            : await UploadAsync(uploaderId, uploaderRole, bytes, name, type, chatClientId);
        uploaded.StatusCode.Should().Be(HttpStatusCode.Created, name);
        var id = await ReadId(uploaded);
        await ScanAsync();
        (await LoadAsync(id)).ScanStatus.Should().Be(ScanStatuses.Clean);
        return id;
    }

    private async Task ScanAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var scanner = scope.ServiceProvider.GetRequiredService<IQuarantineScanner>();
        await scanner.ScanPendingAsync(CancellationToken.None);
    }

    private async Task CleanupAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var cleanup = scope.ServiceProvider.GetRequiredService<IUnsentChatAttachmentCleanup>();
        await cleanup.CleanupExpiredAsync(CancellationToken.None);
    }

    private async Task<MediaFile> SeedChatFileAsync(
        DateTimeOffset uploadedAt,
        string storageKey,
        string scanStatus,
        IReadOnlyList<(string Key, int Width, int Height, string SizeCode)>? thumbnails = null)
    {
        var file = MediaFile.Create(
            "file.bin",
            "application/octet-stream",
            16,
            storageKey,
            Guid.NewGuid().ToString(),
            MediaPurposes.ChatAttachment,
            uploadedAt: uploadedAt,
            chatClientId: Guid.NewGuid(),
            scanStatus: scanStatus);
        if (thumbnails is not null)
        {
            foreach (var thumb in thumbnails)
                file.AddThumbnail(thumb.Key, thumb.Width, thumb.Height, thumb.SizeCode);
        }

        await using var scope = _factory.Services.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
        await repo.AddAsync(file);
        await repo.SaveChangesAsync();
        return file;
    }

    private async Task<MediaFile> SeedDeletedUnpurgedChatFileAsync(
        DateTimeOffset uploadedAt,
        string storageKey,
        IReadOnlyList<(string Key, int Width, int Height, string SizeCode)> thumbnails)
    {
        var file = await SeedChatFileAsync(uploadedAt, storageKey, ScanStatuses.Clean, thumbnails);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        var row = await db.MediaFiles.SingleAsync(item => item.Id == file.Id);
        row.MarkAsDeleted();
        await db.SaveChangesAsync();
        return file;
    }

    private async Task<MediaFile> SeedFileAsync(string purpose, DateTimeOffset uploadedAt, string storageKey)
    {
        var file = MediaFile.Create(
            "file.bin",
            "application/octet-stream",
            16,
            storageKey,
            Guid.NewGuid().ToString(),
            purpose,
            uploadedAt: uploadedAt);
        await using var scope = _factory.Services.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
        await repo.AddAsync(file);
        await repo.SaveChangesAsync();
        return file;
    }

    private async Task ScanInOwnScopeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var scanner = scope.ServiceProvider.GetRequiredService<IQuarantineScanner>();
        await scanner.ScanPendingAsync(CancellationToken.None);
    }

    private async Task<HttpResponseMessage> UploadAsync(
        Guid userId,
        string role,
        byte[] bytes,
        string name,
        string type,
        Guid? clientId = null)
    {
        var path = "/media/upload?purpose=chat-attachment";
        if (clientId is Guid id)
            path += "&clientId=" + id;
        return await UploadRawAsync(userId, role, bytes, name, type, path);
    }

    private async Task<HttpResponseMessage> UploadRawAsync(
        Guid userId,
        string role,
        byte[] bytes,
        string name,
        string type,
        string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            JwtTokenHelper.GenerateToken(userId.ToString(), role));
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(type);
        content.Add(file, "file", name);
        request.Content = content;
        return await _client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, Guid userId, string role)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            JwtTokenHelper.GenerateToken(userId.ToString(), role));
        return await _client.SendAsync(request);
    }

    private static async Task<Guid> ReadId(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<UploadMediaResponse>(Json);
        return body!.Id;
    }

    private async Task<MediaFile> LoadAsync(Guid id)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var repo = scope.ServiceProvider.GetRequiredService<IMediaFileRepository>();
        var file = await repo.GetByIdAsync(id);
        file.Should().NotBeNull();
        return file!;
    }

    private async Task<int> CountAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        return await db.MediaFiles.CountAsync();
    }

    private void ResetAccounts()
    {
        _factory.Accounts.FindAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => new UserAccount(call.Arg<Guid>(), AppRoles.Client));
    }

    private void ResetChatAttachments()
    {
        _factory.ChatAttachments.ClearReceivedCalls();
        _factory.ChatAttachments
            .ListReferencedAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<Guid>());
    }

    private void ResetAntivirus()
    {
        _factory.Antivirus.ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(new AntivirusScanResult(AntivirusVerdict.Clean, null));
    }

    private void ResetOrientedDimensions()
    {
        _factory.ImageProcessingService
            .GetOrientedDimensionsAsync(Arg.Any<Stream>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new ImageDimensions(1920, 1080));
    }

    private static IEnumerable<(Guid Id, string Role)> Callers(Guid managerId, Guid clientId)
    {
        yield return (managerId, AppRoles.Manager);
        yield return (clientId, AppRoles.Client);
        yield return (Guid.NewGuid(), AppRoles.Manager);
        yield return (Guid.NewGuid(), AppRoles.Admin);
    }

    private static string Disposition(HttpResponseMessage response) =>
        response.Content.Headers.ContentDisposition?.ToString()
        ?? Header(response, "Content-Disposition");

    private static string Header(HttpResponseMessage response, string name)
    {
        if (response.Headers.TryGetValues(name, out var values))
            return string.Join(", ", values);
        if (response.Content.Headers.TryGetValues(name, out var content))
            return string.Join(", ", content);
        return string.Empty;
    }

    private static string Cache(HttpResponseMessage response) => Header(response, "Cache-Control");

    private static async Task<List<StatusItem>> ReadStatus(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<StatusBody>(Json);
        return body!.Files.ToList();
    }

    private static string Canonical(string json, Guid id)
    {
        using var doc = JsonDocument.Parse(json);
        var pairs = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (prop.NameEquals("traceId"))
                continue;

            var raw = prop.Value.ValueKind == JsonValueKind.String
                ? prop.Value.GetString() ?? ""
                : prop.Value.GetRawText();
            pairs[prop.Name] = raw.Replace(id.ToString(), "{id}", StringComparison.OrdinalIgnoreCase);
        }

        return string.Join("|", pairs.Select(pair => pair.Key + "=" + pair.Value));
    }

    private static byte[] Pdf() => [0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34];

    private static byte[] Jpeg() => [0xFF, 0xD8, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00];

    private static byte[] Png() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static byte[] Gif() => [0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 0x01, 0x00];

    private static byte[] Webp()
    {
        var bytes = new byte[12];
        bytes[0] = 0x52;
        bytes[1] = 0x49;
        bytes[2] = 0x46;
        bytes[3] = 0x46;
        bytes[8] = 0x57;
        bytes[9] = 0x45;
        bytes[10] = 0x42;
        bytes[11] = 0x50;
        return bytes;
    }

    private sealed record StatusBody(IReadOnlyList<StatusItem> Files);

    private sealed record StatusItem(Guid Id, string? ScanStatus);
}
