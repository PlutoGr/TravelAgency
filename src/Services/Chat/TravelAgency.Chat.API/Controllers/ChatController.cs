using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelAgency.Chat.Application.DTOs;
using TravelAgency.Chat.Application.Features.Conversations;
using TravelAgency.Shared.Contracts.Authorization;

namespace TravelAgency.Chat.API.Controllers;

[ApiController]
[Route("chat")]
[Authorize(Policy = AuthPolicies.RequireAuthenticated)]
public class ChatController : ControllerBase
{
    private readonly IMediator _mediator;

    public ChatController(IMediator mediator)
    {
        _mediator = mediator;
    }

    [HttpGet("conversations")]
    [ProducesResponseType(typeof(ConversationListDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListConversations(
        [FromQuery] string? tab,
        [FromQuery] int? limit,
        [FromQuery] string? cursor,
        [FromQuery] string? q,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new ListConversationsQuery(tab, limit, cursor, q), ct);
        return Ok(result);
    }

    [HttpGet("conversations/me")]
    [ProducesResponseType(typeof(ConversationDetailsDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMyConversation(CancellationToken ct)
    {
        var result = await _mediator.Send(new GetConversationQuery(ConversationLookup.Own, null), ct);
        return Ok(result);
    }

    [HttpGet("conversations/{id:guid}")]
    [ProducesResponseType(typeof(ConversationDetailsDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetConversation(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new GetConversationQuery(ConversationLookup.ById, id), ct);
        return Ok(result);
    }

    [HttpGet("clients/{clientId:guid}/conversation")]
    [ProducesResponseType(typeof(ConversationDetailsDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetClientConversation(Guid clientId, CancellationToken ct)
    {
        var result = await _mediator.Send(new GetConversationQuery(ConversationLookup.ByClient, clientId), ct);
        return Ok(result);
    }

    [HttpGet("conversations/{id:guid}/search")]
    [ProducesResponseType(typeof(ConversationSearchDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> SearchConversation(
        Guid id,
        [FromQuery] string? q,
        [FromQuery] Guid? bookingId,
        [FromQuery] bool withoutBooking,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new SearchConversationMessagesQuery(id, q, bookingId, withoutBooking),
            ct);
        return Ok(result);
    }

    [HttpGet("conversations/{id:guid}/messages")]
    [ProducesResponseType(typeof(MessagePageDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetConversationMessages(
        Guid id,
        [FromQuery] long? beforeSeq,
        [FromQuery] long? afterSeq,
        [FromQuery] long? aroundSeq,
        [FromQuery] int? limit,
        [FromQuery] Guid? bookingId,
        [FromQuery] bool withoutBooking,
        CancellationToken ct)
    {
        var result = await _mediator.Send(
            new GetConversationMessagesQuery(id, beforeSeq, afterSeq, aroundSeq, limit, bookingId, withoutBooking),
            ct);
        return Ok(result);
    }

    [HttpPost("conversations/me/messages")]
    [ProducesResponseType(typeof(ConversationMessageDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> SendToMyConversation(
        [FromBody] SendConversationMessageBody? body,
        CancellationToken ct)
    {
        var result = await _mediator.Send(ToCommand(ConversationSendTarget.Own, null, null, body), ct);
        return Ok(result);
    }

    [HttpPost("conversations/{id:guid}/messages")]
    [ProducesResponseType(typeof(ConversationMessageDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> SendToConversation(
        Guid id,
        [FromBody] SendConversationMessageBody? body,
        CancellationToken ct)
    {
        var result = await _mediator.Send(ToCommand(ConversationSendTarget.ById, id, null, body), ct);
        return Ok(result);
    }

    [HttpPost("clients/{clientId:guid}/messages")]
    [ProducesResponseType(typeof(ConversationMessageDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> SendToClient(
        Guid clientId,
        [FromBody] SendConversationMessageBody? body,
        CancellationToken ct)
    {
        var result = await _mediator.Send(ToCommand(ConversationSendTarget.ByClient, null, clientId, body), ct);
        return Ok(result);
    }

    [HttpPost("conversations/{id:guid}/read")]
    [ProducesResponseType(typeof(ReadStateDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> MarkRead(
        Guid id,
        [FromBody] MarkConversationReadBody? body,
        CancellationToken ct)
    {
        var result = await _mediator.Send(new MarkConversationReadCommand(id, body?.UpToSeq), ct);
        return Ok(result);
    }

    [HttpGet("unread")]
    public async Task<IActionResult> GetUnread(CancellationToken ct)
    {
        var result = await _mediator.Send(new GetUnreadQuery(), ct);
        return Ok(result);
    }

    private static SendConversationMessageCommand ToCommand(
        ConversationSendTarget target,
        Guid? conversationId,
        Guid? clientId,
        SendConversationMessageBody? body) =>
        new(target, conversationId, clientId, body?.ClientMessageId, body?.Text, body?.BookingId, body?.AttachmentIds);
}
