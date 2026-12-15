using FluentValidation;
using MediatR;
using TravelAgency.Chat.Application.Conversations;
using TravelAgency.Chat.Application.DTOs;

namespace TravelAgency.Chat.Application.Features.Conversations;

public enum ConversationSendTarget
{
    Own,
    ById,
    ByClient
}

public enum ConversationLookup
{
    Own,
    ById,
    ByClient
}

public sealed record ListConversationsQuery(string? Tab, int? Limit, string? Cursor, string? Query = null)
    : IRequest<ConversationListDto>;

public sealed class ListConversationsQueryValidator : AbstractValidator<ListConversationsQuery>
{
    public ListConversationsQueryValidator()
    {
        RuleFor(query => query.Tab)
            .Must(tab => tab is "mine" or "all")
            .WithMessage("Параметр tab должен быть mine или all.");

        RuleFor(query => query.Query)
            .Must(ChatSearchPattern.IsAcceptableListQuery)
            .WithMessage("Параметр q не длиннее 100 символов.");
    }
}

public sealed record GetConversationQuery(ConversationLookup Lookup, Guid? Id)
    : IRequest<ConversationDetailsDto>;

public sealed record GetConversationMessagesQuery(
    Guid ConversationId,
    long? BeforeSeq,
    long? AfterSeq,
    long? AroundSeq,
    int? Limit,
    Guid? BookingId,
    bool WithoutBooking) : IRequest<MessagePageDto>;

public sealed class GetConversationMessagesQueryValidator : AbstractValidator<GetConversationMessagesQuery>
{
    public GetConversationMessagesQueryValidator()
    {
        RuleFor(query => query)
            .Must(query => Count(query.BeforeSeq, query.AfterSeq, query.AroundSeq) <= 1)
            .WithMessage("beforeSeq, afterSeq и aroundSeq взаимно исключают друг друга.");

        RuleFor(query => query)
            .Must(query => !(query.BookingId is not null && query.WithoutBooking))
            .WithMessage("bookingId и withoutBooking взаимно исключают друг друга.");

        RuleFor(query => query.BeforeSeq).GreaterThanOrEqualTo(0).When(query => query.BeforeSeq is not null);
        RuleFor(query => query.AfterSeq).GreaterThanOrEqualTo(0).When(query => query.AfterSeq is not null);
        RuleFor(query => query.AroundSeq).GreaterThanOrEqualTo(0).When(query => query.AroundSeq is not null);
        RuleFor(query => query.BookingId).NotEqual(Guid.Empty).When(query => query.BookingId is not null);
    }

    private static int Count(long? before, long? after, long? around)
    {
        var count = 0;
        if (before is not null)
            count++;
        if (after is not null)
            count++;
        if (around is not null)
            count++;
        return count;
    }
}

public sealed record SendConversationMessageCommand(
    ConversationSendTarget Target,
    Guid? ConversationId,
    Guid? ClientId,
    string? ClientMessageId,
    string? Text,
    Guid? BookingId,
    IReadOnlyList<Guid>? AttachmentIds = null) : IRequest<ConversationMessageDto>;

public sealed class SendConversationMessageCommandValidator : AbstractValidator<SendConversationMessageCommand>
{
    public const int MaxTextLength = 10_000;

    public SendConversationMessageCommandValidator()
    {
        RuleFor(command => command.ClientMessageId)
            .NotEmpty()
            .WithMessage("clientMessageId обязателен.")
            .MaximumLength(100);

        RuleFor(command => command.Text)
            .MaximumLength(MaxTextLength)
            .WithMessage($"Текст не длиннее {MaxTextLength} символов.");

        RuleFor(command => command.Text)
            .NotEmpty()
            .When(command => command.AttachmentIds is not { Count: > 0 })
            .WithMessage("Текст или вложения обязательны.");

        RuleFor(command => command.BookingId)
            .NotEqual(Guid.Empty)
            .When(command => command.BookingId is not null);

        RuleFor(command => command.AttachmentIds)
            .Must(ids => ids is null || ids.All(id => id != Guid.Empty))
            .WithMessage("Идентификатор вложения пустой.");
    }
}

public sealed record MarkConversationReadCommand(Guid ConversationId, long? UpToSeq)
    : IRequest<ReadStateDto>;

public sealed class MarkConversationReadCommandValidator : AbstractValidator<MarkConversationReadCommand>
{
    public MarkConversationReadCommandValidator()
    {
        RuleFor(command => command.UpToSeq)
            .NotNull()
            .GreaterThan(0)
            .WithMessage("upToSeq должен быть положительным.");
    }
}

public sealed record SearchConversationMessagesQuery(
    Guid ConversationId,
    string? Query,
    Guid? BookingId,
    bool WithoutBooking) : IRequest<ConversationSearchDto>;

public sealed class SearchConversationMessagesQueryValidator : AbstractValidator<SearchConversationMessagesQuery>
{
    public SearchConversationMessagesQueryValidator()
    {
        RuleFor(query => query)
            .Must(query => ChatSearchPattern.IsAcceptableConversationQuery(query.Query))
            .WithMessage("Параметр q обязателен и не длиннее 100 символов.");

        RuleFor(query => query)
            .Must(query => !(query.BookingId is not null && query.WithoutBooking))
            .WithMessage("bookingId и withoutBooking взаимно исключают друг друга.");

        RuleFor(query => query.BookingId)
            .NotEqual(Guid.Empty)
            .When(query => query.BookingId is not null);
    }
}

public sealed record GetUnreadQuery : IRequest<object>;
