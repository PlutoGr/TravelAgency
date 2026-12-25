using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using TravelAgency.Media.Application.Exceptions;
using TravelAgency.Media.Application.Interfaces;
using TravelAgency.Media.Infrastructure.Repositories;
using TravelAgency.Media.Infrastructure.Scanning;

namespace TravelAgency.Media.UnitTests.Infrastructure;

public class ClamAvScannerTests
{
    [Theory]
    [InlineData("stream: OK")]
    [InlineData(" stream: OK\n")]
    public void Parse_ExactOkTail_IsClean(string line)
    {
        var result = ClamAvScanner.Parse(line);

        result.Verdict.Should().Be(AntivirusVerdict.Clean);
    }

    [Theory]
    [InlineData("OK")]
    [InlineData("stream: NOT OK")]
    [InlineData("stream: OK FOUND")]
    public void Parse_FoundSuffixWins_AndLooseOkIsNotClean(string line)
    {
        var result = ClamAvScanner.Parse(line);

        if (line.TrimEnd().EndsWith(" FOUND", StringComparison.Ordinal))
            result.Verdict.Should().Be(AntivirusVerdict.Infected);
        else
            result.Verdict.Should().Be(AntivirusVerdict.Unavailable);
    }

    [Fact]
    public void Parse_Found_IsInfected()
    {
        var result = ClamAvScanner.Parse("stream: Eicar-Test-Signature FOUND");

        result.Verdict.Should().Be(AntivirusVerdict.Infected);
        result.Signature.Should().Be("Eicar-Test-Signature");
    }
}

public class UploadReservationTests
{
    [Fact]
    public void ThirdSerializationConflict_IsUnavailable_EarlierAttemptsRetry()
    {
        var conflict = new PostgresException(
            "could not serialize access",
            "ERROR",
            "ERROR",
            PostgresErrorCodes.SerializationFailure);

        var retry = () => MediaFileRepository.FailReservationIfConflictPersists(2, conflict);
        retry.Should().NotThrow();

        var giveUp = () => MediaFileRepository.FailReservationIfConflictPersists(3, conflict);
        giveUp.Should().Throw<UploadReservationUnavailableException>();

        var other = () => MediaFileRepository.FailReservationIfConflictPersists(3, new InvalidOperationException("other"));
        other.Should().NotThrow();
    }

    [Fact]
    public async Task CompletedTransactionRollback_DoesNotThrow_OpenRollbackStillRuns()
    {
        var completed = Substitute.For<IDbContextTransaction>();
        completed.RollbackAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(
                "This NpgsqlTransaction has completed; it is no longer usable."));

        var ignoreCompleted = () => MediaFileRepository.RollbackReservationAsync(completed);
        await ignoreCompleted.Should().NotThrowAsync();

        var wrapped = new InvalidOperationException(
            "commit failed",
            new InvalidOperationException("This NpgsqlTransaction has completed; it is no longer usable."));
        MediaFileRepository.IsCompletedTransaction(wrapped).Should().BeTrue();
        MediaFileRepository.IsCompletedTransaction(new InvalidOperationException("other")).Should().BeFalse();

        var open = Substitute.For<IDbContextTransaction>();
        open.RollbackAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        await MediaFileRepository.RollbackReservationAsync(open);
        await open.Received(1).RollbackAsync(CancellationToken.None);

        var broken = Substitute.For<IDbContextTransaction>();
        broken.RollbackAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("connection closed"));
        var fail = () => MediaFileRepository.RollbackReservationAsync(broken);
        await fail.Should().ThrowAsync<InvalidOperationException>().WithMessage("connection closed");
    }
}
