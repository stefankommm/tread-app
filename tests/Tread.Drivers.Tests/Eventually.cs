namespace Tread.Drivers.Tests;

/// <summary>Waits for something a continuation on the thread pool does.</summary>
public static class Eventually
{
    public static async Task True(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail("The condition never came true.");
            await Task.Delay(5);
        }
    }
}
