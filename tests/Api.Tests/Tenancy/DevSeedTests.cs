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

    /// <summary>
    /// EF's ExecuteSqlRaw formats the text it is given, so a brace pair in the seed is not SQL to
    /// it, it is a placeholder, and the run dies with a FormatException before the seed is
    /// applied. That is what stopped the migration container at startup once; this is the guard.
    /// </summary>
    [Fact]
    public void The_Development_Seed_Has_No_Brace_Pair_For_EF_To_Format()
    {
        var sql = DevSeedRunner.SeedSql();

        Assert.DoesNotContain("{", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("}", sql, StringComparison.Ordinal);
    }
}
