using TravelAgency.Media.Application.Services;
using TravelAgency.Media.Domain;
using TravelAgency.Media.Domain.Entities;

namespace TravelAgency.Media.UnitTests.Application.Services;

public class AttachmentContentDispositionTests
{
    [Fact]
    public void Tk18_StripsControlsQuotesAndPath_AndKeepsCyrillicInFilenameStar()
    {
        var header = AttachmentContentDisposition.Build("\"../../say\\\"hi\\\"\r\nотчёт.pdf\"");

        header.Should().StartWith("attachment;");
        header.Should().NotContain("\r");
        header.Should().NotContain("\n");
        header.Should().NotContain("../");
        header.Should().Contain("filename*=UTF-8''");
        var star = header.Split("filename*=UTF-8''", StringSplitOptions.None)[1];
        Uri.UnescapeDataString(star).Should().Be("отчёт.pdf");
        header.Should().Contain("filename=\"_____.pdf\"");
    }

    [Theory]
    [InlineData("../../x", "x")]
    [InlineData("a\"b\r\nc.txt", "abc.txt")]
    [InlineData("отчёт.pdf", "отчёт.pdf")]
    public void SafeName_DropsPathAndControls(string original, string expected)
    {
        AttachmentContentDisposition.SafeName(original).Should().Be(expected);
    }

    [Fact]
    public void SafeName_DropsFormatCharacters()
    {
        var name = "report\u202Etxt.exe";

        AttachmentContentDisposition.SafeName(name).Should().Be("reporttxt.exe");
        var header = AttachmentContentDisposition.Build(name);
        header.Should().NotContain("\u202E");
        Uri.UnescapeDataString(header.Split("filename*=UTF-8''", StringSplitOptions.None)[1])
            .Should().Be("reporttxt.exe");
    }

    [Fact]
    public void DownloadContentType_UnknownType_IsOctetStream()
    {
        var zip = MediaFile.Create(
            "notes.zip",
            "application/zip",
            10,
            "key",
            "owner",
            MediaPurposes.ChatAttachment,
            chatClientId: Guid.NewGuid(),
            scanStatus: ScanStatuses.Clean);

        MediaReadPolicy.DownloadContentType(zip).Should().Be("application/octet-stream");
        zip.Thumbnails.Should().BeEmpty();
    }

    [Fact]
    public void DownloadContentType_ImageWithScriptExtension_IsOctetStream()
    {
        var htmlNamedJpeg = MediaFile.Create(
            "page.html",
            "image/jpeg",
            10,
            "key",
            "owner",
            MediaPurposes.ChatAttachment,
            8,
            8,
            scanStatus: ScanStatuses.Clean);
        var photo = MediaFile.Create(
            "photo.jpg",
            "image/jpeg",
            10,
            "key",
            "owner",
            MediaPurposes.ChatAttachment,
            8,
            8,
            scanStatus: ScanStatuses.Clean);
        var declaredOnly = MediaFile.Create(
            "note.jpg",
            "image/jpeg",
            10,
            "key",
            "owner",
            MediaPurposes.ChatAttachment,
            scanStatus: ScanStatuses.Clean);
        photo.AddThumbnail("key-preview-feed", 20, 20, MediaPurposes.ChatPreviewSize);

        MediaReadPolicy.DownloadContentType(htmlNamedJpeg).Should().Be(AttachmentContentDisposition.OctetStream);
        MediaReadPolicy.DownloadContentType(declaredOnly).Should().Be(AttachmentContentDisposition.OctetStream);
        MediaReadPolicy.DownloadContentType(photo).Should().Be("image/jpeg");
    }
}
