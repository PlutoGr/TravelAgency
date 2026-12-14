using TravelAgency.Chat.Domain.Entities;

namespace TravelAgency.Chat.Domain.Models;

public sealed record AppendedChatMessage(ChatMessage Message, bool Created);
