using NUnit.Framework;

namespace DOL.GS.Tests;

[TestFixture]
public sealed class UT_LogRateLimiter
{
    [Test]
    public void ARepeatedKeyLogsOncePerWindowAndReportsWhatItSuppressed()
    {
        var limiter = new LogRateLimiter();

        Assert.That(limiter.Allow("group-a", 1_000, 60_000, out int suppressed), Is.True);
        Assert.That(suppressed, Is.EqualTo(0));

        Assert.That(limiter.Allow("group-a", 1_001, 60_000, out _), Is.False);
        Assert.That(limiter.Allow("group-a", 2_000, 60_000, out _), Is.False);

        Assert.That(limiter.Allow("group-a", 61_000, 60_000, out suppressed), Is.True);
        Assert.That(suppressed, Is.EqualTo(2));
        Assert.That(LogRateLimiter.SuppressedSuffix(suppressed), Is.EqualTo(" suppressed=2"));
    }

    [Test]
    public void DifferentKeysAreIndependent()
    {
        var limiter = new LogRateLimiter();

        Assert.That(limiter.Allow("group-a", 1_000, 60_000, out _), Is.True);
        Assert.That(limiter.Allow("group-b", 1_000, 60_000, out _), Is.True);
        Assert.That(limiter.Allow("group-a", 1_001, 60_000, out _), Is.False);
        Assert.That(limiter.Allow("group-b", 1_001, 60_000, out _), Is.False);
    }

    [Test]
    public void TheWindowEndsAtTheBoundaryAndClearResetsTheKey()
    {
        var limiter = new LogRateLimiter();

        Assert.That(limiter.Allow("key", 1_000, 5_000, out _), Is.True);
        Assert.That(limiter.Allow("key", 5_999, 5_000, out _), Is.False);
        Assert.That(limiter.Allow("key", 6_000, 5_000, out int suppressed), Is.True);
        Assert.That(suppressed, Is.EqualTo(1));

        limiter.Clear();
        Assert.That(limiter.Allow("key", 6_001, 5_000, out suppressed), Is.True);
        Assert.That(suppressed, Is.EqualTo(0));
    }

    [Test]
    public void AnEmptyKeyOrInvalidWindowAlwaysAllows()
    {
        var limiter = new LogRateLimiter();

        Assert.That(limiter.Allow(string.Empty, 1_000, 60_000, out int suppressed), Is.True);
        Assert.That(suppressed, Is.EqualTo(0));
        Assert.That(limiter.Allow("key", 1_000, 0, out suppressed), Is.True);
        Assert.That(suppressed, Is.EqualTo(0));
    }
}
