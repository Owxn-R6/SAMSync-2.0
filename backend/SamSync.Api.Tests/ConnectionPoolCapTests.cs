using Npgsql;
using SamSyncOrbit.SharedData;
using Xunit;

public class ConnectionPoolCapTests
{
    [Fact]
    public void Caps_the_pool_when_the_string_sets_none()
    {
        var b = new NpgsqlConnectionStringBuilder(SharedDataServiceCollectionExtensions.Capped("Host=h;Database=d;Username=u"));
        Assert.Equal(8, b.MaxPoolSize);
        Assert.Equal(60, b.ConnectionIdleLifetime);
    }

    [Fact]
    public void Keeps_a_pool_size_set_in_the_string()
    {
        var b = new NpgsqlConnectionStringBuilder(SharedDataServiceCollectionExtensions.Capped("Host=h;Database=d;Username=u;Maximum Pool Size=20"));
        Assert.Equal(20, b.MaxPoolSize);
    }
}
