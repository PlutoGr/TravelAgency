using FluentValidation;

namespace TravelAgency.Booking.Application.Features.Bookings.Commands.CreateBooking;

public sealed class CreateBookingCommandValidator : AbstractValidator<CreateBookingCommand>
{
    public CreateBookingCommandValidator()
    {
        RuleFor(x => x.Request)
            .Must(HasExactlyOneSubject)
            .WithMessage("Нужно указать ровно одно из полей TourId и OfferId.");
        RuleFor(x => x.Request.Comment)
            .MaximumLength(1000);
        RuleFor(x => x.Request.Party!.Adults)
            .InclusiveBetween(1, 6)
            .When(x => x.Request.OfferId is not null && x.Request.Party is not null)
            .WithMessage("Число взрослых должно быть от 1 до 6.");
        RuleFor(x => x.Request.Party!.ChildAges)
            .Must(ages => ages is null || ages.Count <= 3)
            .When(x => x.Request.OfferId is not null && x.Request.Party is not null)
            .WithMessage("Можно указать не больше трёх детей.");
        RuleFor(x => x.Request.Party!.ChildAges)
            .Must(ages => ages is null || ages.All(age => age >= 0 && age <= 17))
            .When(x => x.Request.OfferId is not null && x.Request.Party is not null)
            .WithMessage("Возраст ребёнка должен быть от 0 до 17.");
    }

    private static bool HasExactlyOneSubject(DTOs.Requests.CreateBookingRequest request)
    {
        var hasTour = request.TourId is Guid tourId && tourId != Guid.Empty;
        var hasOffer = request.OfferId is Guid offerId && offerId != Guid.Empty;
        return hasTour ^ hasOffer;
    }
}
