using ReservationIngest.Tests.Infrastructure;

namespace ReservationIngest.Tests;

public class SmokeTests
{
    [Fact]
    public void Factory_Boots()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();

        Assert.NotNull(client);
    }
}
