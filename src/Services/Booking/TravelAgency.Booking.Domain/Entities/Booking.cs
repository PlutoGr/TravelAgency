using System.Text.Json;
using TravelAgency.Booking.Domain.Enums;
using TravelAgency.Booking.Domain.Exceptions;
using TravelAgency.Booking.Domain.ValueObjects;

namespace TravelAgency.Booking.Domain.Entities;

public class Booking
{
    private readonly List<Proposal> _proposals = [];
    private readonly List<BookingStatusHistory> _statusHistory = [];
    private readonly List<BookingAssignmentHistory> _assignmentHistory = [];
    private readonly List<OutboxMessage> _outboxMessages = [];

    public const int MaxTourTitleSnapshotLength = 200;

    public Guid Id { get; private set; }
    public Guid ClientId { get; private set; }
    public Guid? TourId { get; private set; }
    public string SubjectKind { get; private set; } = SubjectKinds.Tour;
    public string? TourTitleSnapshot { get; private set; }
    public int? TourDurationDaysSnapshot { get; private set; }
    public BookingOfferSnapshot? OfferSnapshot { get; private set; }
    public BookingSubjectSnapshot? SubjectSnapshot { get; private set; }
    public string? Comment { get; private set; }
    public BookingStatus Status { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public Guid? AssignedManagerId { get; private set; }
    public DateTime? AssignedAt { get; private set; }

    public IReadOnlyCollection<Proposal> Proposals => _proposals.AsReadOnly();
    public IReadOnlyCollection<BookingStatusHistory> StatusHistory => _statusHistory.AsReadOnly();
    public IReadOnlyCollection<BookingAssignmentHistory> AssignmentHistory => _assignmentHistory.AsReadOnly();
    public IReadOnlyCollection<OutboxMessage> OutboxMessages => _outboxMessages.AsReadOnly();

    private Booking() { }

    public static Booking Create(Guid clientId, Guid tourId, string? comment, Guid? assignedManagerId = null)
    {
        if (clientId == Guid.Empty)
            throw new BookingDomainException("ClientId must not be empty.");

        if (tourId == Guid.Empty)
            throw new BookingDomainException("TourId must not be empty.");

        if (assignedManagerId == Guid.Empty)
            throw new BookingDomainException("assignedManagerId must not be empty.");

        var createdAt = DateTime.UtcNow;
        var booking = new Booking
        {
            Id = Guid.NewGuid(),
            ClientId = clientId,
            TourId = tourId,
            SubjectKind = SubjectKinds.Tour,
            Comment = comment,
            Status = BookingStatus.New,
            CreatedAt = createdAt
        };

        booking._statusHistory.Add(
            BookingStatusHistory.Create(booking.Id, BookingStatus.New, clientId));

        if (assignedManagerId is Guid managerId)
        {
            booking.AssignedManagerId = managerId;
            booking.AssignedAt = createdAt;
            booking._assignmentHistory.Add(
                BookingAssignmentHistory.Create(booking.Id, null, managerId, clientId, null));
        }

        return booking;
    }

    public static Booking CreateForOffer(Guid clientId, string? comment, Guid? assignedManagerId = null)
    {
        if (clientId == Guid.Empty)
            throw new BookingDomainException("ClientId must not be empty.");

        if (assignedManagerId == Guid.Empty)
            throw new BookingDomainException("assignedManagerId must not be empty.");

        var createdAt = DateTime.UtcNow;
        var booking = new Booking
        {
            Id = Guid.NewGuid(),
            ClientId = clientId,
            TourId = null,
            SubjectKind = SubjectKinds.Offer,
            Comment = comment,
            Status = BookingStatus.New,
            CreatedAt = createdAt
        };

        booking._statusHistory.Add(
            BookingStatusHistory.Create(booking.Id, BookingStatus.New, clientId));

        if (assignedManagerId is Guid managerId)
        {
            booking.AssignedManagerId = managerId;
            booking.AssignedAt = createdAt;
            booking._assignmentHistory.Add(
                BookingAssignmentHistory.Create(booking.Id, null, managerId, clientId, null));
        }

        return booking;
    }

    public void AttachOfferSnapshot(BookingOfferSnapshot snapshot)
    {
        if (SubjectKind != SubjectKinds.Offer)
            throw new BookingDomainException("Offer snapshot belongs only to an offer booking.");
        OfferSnapshot = snapshot;
        TourTitleSnapshot = snapshot.Title.Length > MaxTourTitleSnapshotLength
            ? snapshot.Title[..MaxTourTitleSnapshotLength]
            : snapshot.Title;
        TourDurationDaysSnapshot = snapshot.Nights;
    }

    /// <summary>
    /// Запоминает название и длительность тура на момент создания. Прежние заявки остаются без снимка.
    /// </summary>
    public void RememberTourSnapshot(string title, int durationDays)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new BookingDomainException("Tour title snapshot must not be empty.");

        var stored = title.Trim();
        if (stored.Length > MaxTourTitleSnapshotLength)
            throw new BookingDomainException(
                $"Tour title snapshot must not exceed {MaxTourTitleSnapshotLength} characters.");

        if (durationDays < 0)
            throw new BookingDomainException("Tour duration snapshot must not be negative.");

        TourTitleSnapshot = stored;
        TourDurationDaysSnapshot = durationDays;
    }

    /// <summary>
    /// Пишет снимок предмета тура. Уже сохранённый снимок не перезаписывается.
    /// </summary>
    public void AttachSubjectSnapshot(BookingSubjectSnapshot snapshot)
    {
        if (SubjectKind != SubjectKinds.Tour)
            throw new BookingDomainException("Subject snapshot belongs only to a tour booking.");
        if (SubjectSnapshot is not null)
            return;

        SubjectSnapshot = snapshot;
        if (string.IsNullOrWhiteSpace(TourTitleSnapshot) && !string.IsNullOrWhiteSpace(snapshot.Title))
            RememberTourSnapshot(snapshot.Title, snapshot.DurationDays);
    }

    /// <summary>
    /// Назначает ответственного. Возвращает false, если менеджер уже тот же: история и дата не меняются.
    /// </summary>
    public bool AssignManager(Guid managerId, Guid changedByUserId, Guid? expectedManagerId, string? comment)
    {
        if (managerId == Guid.Empty)
            throw new BookingDomainException("ManagerId must not be empty.");

        if (changedByUserId == Guid.Empty)
            throw new BookingDomainException("changedByUserId must not be empty.");

        var normalizedComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (normalizedComment is { Length: > 500 })
            throw new BookingDomainException("Comment must not exceed 500 characters.");

        if (Status is BookingStatus.Closed or BookingStatus.Cancelled)
            throw new BookingDomainException(
                $"Cannot assign a manager to a booking with status '{Status}'.");

        if (AssignedManagerId != expectedManagerId)
            throw new BookingAssignmentConflictException();

        if (AssignedManagerId == managerId)
            return false;

        var previousManagerId = AssignedManagerId;
        var changedAt = DateTime.UtcNow;
        AssignedManagerId = managerId;
        AssignedAt = changedAt;
        UpdatedAt = changedAt;

        _assignmentHistory.Add(BookingAssignmentHistory.Create(
            Id, previousManagerId, managerId, changedByUserId, normalizedComment));

        return true;
    }

    /// <summary>
    /// Незавершённые статусы: New, InProgress, ProposalSent, Confirmed.
    /// Closed и Cancelled остаются за менеджером.
    /// </summary>
    public static bool IsUnfinished(BookingStatus status) =>
        status is BookingStatus.New
            or BookingStatus.InProgress
            or BookingStatus.ProposalSent
            or BookingStatus.Confirmed;

    /// <summary>
    /// Снимает закрепление и возвращает незавершённую заявку в очередь.
    /// Возвращает false, если ответственного уже нет.
    /// </summary>
    public bool ReturnToQueue(Guid changedByUserId)
    {
        if (changedByUserId == Guid.Empty)
            throw new BookingDomainException("changedByUserId must not be empty.");

        if (!IsUnfinished(Status))
            throw new BookingDomainException(
                $"Cannot return a booking with status '{Status}' to the queue.");

        if (AssignedManagerId is null)
            return false;

        var previousManagerId = AssignedManagerId;
        var changedAt = DateTime.UtcNow;
        AssignedManagerId = null;
        AssignedAt = null;
        UpdatedAt = changedAt;

        _assignmentHistory.Add(BookingAssignmentHistory.Create(
            Id, previousManagerId, null, changedByUserId, null));

        return true;
    }

    public void TransitionTo(BookingStatus newStatus, Guid changedByUserId)
    {
        if (!IsValidTransition(Status, newStatus))
            throw new BookingDomainException(
                $"Cannot transition booking from '{Status}' to '{newStatus}'.");

        if (newStatus == BookingStatus.ProposalSent && _proposals.Count == 0)
            throw new BookingDomainException(
                "At least one proposal must exist before transitioning to 'ProposalSent'.");

        Status = newStatus;
        UpdatedAt = DateTime.UtcNow;

        _statusHistory.Add(BookingStatusHistory.Create(Id, newStatus, changedByUserId));
    }

    public void AddProposal(Guid managerId, TourSnapshot snapshot, string? notes)
    {
        if (managerId == Guid.Empty)
            throw new BookingDomainException("ManagerId must not be empty.");

        if (Status is BookingStatus.Closed or BookingStatus.Cancelled)
            throw new BookingDomainException(
                $"Cannot add a proposal to a booking with status '{Status}'.");

        var proposal = Proposal.Create(Id, managerId, snapshot, notes);
        _proposals.Add(proposal);

        var payload = JsonSerializer.Serialize(new
        {
            BookingId = Id,
            ProposalId = proposal.Id,
            ManagerId = managerId,
            TourId = snapshot.TourId,
            snapshot.Title,
            snapshot.Price,
            snapshot.Currency
        });

        _outboxMessages.Add(OutboxMessage.Create("ProposalSent", payload));

        UpdatedAt = DateTime.UtcNow;
    }

    public void ConfirmProposal(Guid proposalId)
    {
        var proposal = _proposals.FirstOrDefault(p => p.Id == proposalId)
            ?? throw new BookingDomainException($"Proposal '{proposalId}' not found in this booking.");

        proposal.Confirm();
        TransitionTo(BookingStatus.Confirmed, ClientId);
    }

    private static bool IsValidTransition(BookingStatus current, BookingStatus next) =>
        (current, next) switch
        {
            (BookingStatus.New, BookingStatus.InProgress) => true,
            (BookingStatus.New, BookingStatus.Cancelled) => true,
            (BookingStatus.InProgress, BookingStatus.ProposalSent) => true,
            (BookingStatus.InProgress, BookingStatus.Cancelled) => true,
            (BookingStatus.ProposalSent, BookingStatus.Confirmed) => true,
            (BookingStatus.ProposalSent, BookingStatus.InProgress) => true,
            (BookingStatus.ProposalSent, BookingStatus.Cancelled) => true,
            (BookingStatus.Confirmed, BookingStatus.Closed) => true,
            (BookingStatus.Confirmed, BookingStatus.Cancelled) => true,
            _ => false
        };
}
