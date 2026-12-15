using FluentValidation;
using Microsoft.Extensions.Options;
using TravelAgency.Media.Application.Services;
using TravelAgency.Media.Application.Settings;
using TravelAgency.Media.Domain;

namespace TravelAgency.Media.Application.Features.Upload;

public sealed class UploadMediaCommandValidator : AbstractValidator<UploadMediaCommand>
{
    public UploadMediaCommandValidator(IOptions<UploadSettings> settings)
    {
        var s = settings.Value;

        RuleFor(x => x.FileName)
            .NotEmpty().WithMessage("File name is required.");

        RuleFor(x => x.FileName)
            .MaximumLength(255)
            .WithMessage("File name must not exceed 255 characters.")
            .When(x => MediaPurposes.IsChatAttachment(x.Purpose));

        RuleFor(x => x.ContentType)
            .MaximumLength(128)
            .WithMessage("Content type must not exceed 128 characters.")
            .When(x => MediaPurposes.IsChatAttachment(x.Purpose));

        RuleFor(x => x.FileContent)
            .Must(stream => stream != null && stream.CanSeek)
            .WithMessage("File stream must be seekable for validation.");

        RuleFor(x => x.ContentType)
            .NotEmpty();

        RuleFor(x => x.ContentType)
            .Must(ct => s.AllowedMimeTypes.Contains(ct))
            .WithMessage($"Content type must be one of: {string.Join(", ", s.AllowedMimeTypes)}.")
            .When(x => !MediaPurposes.IsChatAttachment(x.Purpose));

        RuleFor(x => x.SizeBytes)
            .GreaterThan(0).WithMessage("File must not be empty.")
            .LessThanOrEqualTo(s.MaxFileSizeBytes)
            .WithMessage($"File size must not exceed {s.MaxFileSizeBytes / (1024 * 1024)} MB.")
            .When(x => !MediaPurposes.IsAvatar(x.Purpose)
                && !MediaPurposes.IsTripPhoto(x.Purpose)
                && !MediaPurposes.IsChatAttachment(x.Purpose));

        RuleFor(x => x.Purpose)
            .Must(purpose =>
                string.IsNullOrWhiteSpace(purpose)
                || MediaPurposes.IsTourImage(purpose)
                || MediaPurposes.IsAvatar(purpose)
                || MediaPurposes.IsTripPhoto(purpose)
                || MediaPurposes.IsChatAttachment(purpose))
            .WithMessage("Purpose must be 'tour-image', 'avatar', 'trip-photo' or 'chat-attachment' when provided.");

        When(x => MediaPurposes.IsChatAttachment(x.Purpose), () =>
        {
            RuleFor(x => x.SizeBytes)
                .GreaterThan(0).WithMessage("File must not be empty.")
                .LessThanOrEqualTo(MediaPurposes.ChatAttachmentMaxFileSizeBytes)
                .WithMessage("File size must not exceed 25 MB.");
        });

        When(x => MediaPurposes.IsTourImage(x.Purpose), () =>
        {
            RuleFor(x => x.ContentType)
                .Must(TourImageContentTypes.IsAllowed)
                .WithMessage("Tour images must be jpeg, png, or webp.");
        });

        When(x => MediaPurposes.IsAvatar(x.Purpose), () =>
        {
            RuleFor(x => x.ContentType)
                .Must(TourImageContentTypes.IsAllowed)
                .WithMessage("Подходят JPG, PNG или WebP.");

            RuleFor(x => x.SizeBytes)
                .GreaterThan(0).WithMessage("File must not be empty.")
                .LessThanOrEqualTo(AvatarSizes.MaxFileSizeBytes)
                .WithMessage("Файл больше 5 МБ.");
        });

        When(x => MediaPurposes.IsTripPhoto(x.Purpose), () =>
        {
            RuleFor(x => x.ContentType)
                .Must(TourImageContentTypes.IsAllowed)
                .WithMessage("Подходят JPG, PNG или WebP.");

            RuleFor(x => x.SizeBytes)
                .GreaterThan(0).WithMessage("File must not be empty.")
                .LessThanOrEqualTo(TripPhotoSizes.MaxFileSizeBytes)
                .WithMessage("Файл больше 5 МБ.");
        });

        RuleFor(x => x)
            .MustAsync(ValidateContentMatchesDeclaredType)
            .When(x => !MediaPurposes.IsChatAttachment(x.Purpose))
            .WithMessage("File content does not match declared content type.");
    }

    private static async Task<bool> ValidateContentMatchesDeclaredType(UploadMediaCommand command, CancellationToken ct)
    {
        return await FileContentValidator.ValidateAsync(command.FileContent, command.ContentType, ct);
    }
}
