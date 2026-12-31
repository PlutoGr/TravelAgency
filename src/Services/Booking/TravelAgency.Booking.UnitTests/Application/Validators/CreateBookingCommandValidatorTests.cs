using TravelAgency.Booking.Application.DTOs.Requests;
using TravelAgency.Booking.Application.Features.Bookings.Commands.CreateBooking;

namespace TravelAgency.Booking.UnitTests.Application.Validators;

public class CreateBookingCommandValidatorTests
{
    private readonly CreateBookingCommandValidator _validator = new();
    private static readonly Guid OfferId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    [Fact]
    public async Task Validate_WithValidOfferId_ShouldBeValid()
    {
        var command = new CreateBookingCommand(new CreateBookingRequest(
            OfferId: OfferId, Party: new BookingPartyRequest(2, [])));

        var result = await _validator.ValidateAsync(command);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task Validate_WithTourIdOnly_ShouldBeInvalid()
    {
        var command = new CreateBookingCommand(new CreateBookingRequest(Guid.NewGuid(), null));

        var result = await _validator.ValidateAsync(command);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Validate_WithNeitherSubject_ShouldBeInvalid()
    {
        var command = new CreateBookingCommand(new CreateBookingRequest(Comment: "без предмета"));

        var result = await _validator.ValidateAsync(command);

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task Validate_WithComment_ShouldBeValid()
    {
        var command = new CreateBookingCommand(new CreateBookingRequest(
            Comment: "I want a window seat",
            OfferId: OfferId,
            Party: new BookingPartyRequest(2, [])));

        var result = await _validator.ValidateAsync(command);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task Validate_WithNullComment_ShouldBeValid()
    {
        var command = new CreateBookingCommand(new CreateBookingRequest(
            OfferId: OfferId, Party: new BookingPartyRequest(2, [])));

        var result = await _validator.ValidateAsync(command);

        result.IsValid.Should().BeTrue();
    }
}
