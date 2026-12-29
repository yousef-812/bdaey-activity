using Bdaey.Api.Tenancy;
using Xunit;

namespace Bdaey.Api.Tests.Tenancy;

/// <summary>
/// The development seed writes tenant settings that nothing else validates, so the currency
/// rule is enforced there by hand. This is the test that keeps a second currency out of it.
/// </summary>
public sealed class DevSeedTests
{
    [Fact]
    public void The_Development_Seed_Only_Seeds_The_One_Currency()
    {
        Assert.Null(DevSeedRunner.UnsupportedSeededCurrency());
    }

}
