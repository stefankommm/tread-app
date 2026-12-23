using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tread.Bluetooth;
using Tread.Drivers;

namespace Tread.App.Api;

/// <summary>What every route shares: the JSON settings, the Problem answer, and reading days.</summary>
internal static class Http
{
    /// <summary>Enums as the contract's lower-camel strings ("poweredOn", "stepsAndSpeed"), both ways; numbers for
    /// enums are refused, so a typo cannot pick a value by position.</summary>
    public static void Configure(JsonSerializerOptions options) =>
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));

    /// <summary>Anything that is not 2xx: <c>{ "message": ... }</c>, in words for the user.</summary>
    public static IResult Problem(string message, int status) => Results.Json(new ProblemDto(message), statusCode: status);

    public static IResult NotFound(string message) => Problem(message, StatusCodes.Status404NotFound);

    public static IResult BadRequest(string message) => Problem(message, StatusCodes.Status400BadRequest);

    /// <summary>A treadmill command: refused by the treadmill (or none connected) is 409, Bluetooth failing is 502,
    /// both with the driver's message.</summary>
    public static async Task<IResult> TreadmillCommand(Func<Task<IResult>> command)
    {
        try
        {
            return await command();
        }
        catch (TreadmillException e)
        {
            return Problem(e.Message, StatusCodes.Status409Conflict);
        }
        catch (BleException e)
        {
            return Problem(e.Message, StatusCodes.Status502BadGateway);
        }
    }

    /// <summary>A local day as the contract writes it, "YYYY-MM-DD".</summary>
    public static bool TryDay(string? text, out DateOnly day) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);

    /// <summary>The message of an argument check, without .NET's "(Parameter 'x')" tail.</summary>
    public static string Message(ArgumentException e) =>
        e.ParamName is { } name ? e.Message.Replace($" (Parameter '{name}')", "", StringComparison.Ordinal).Split('\n')[0].Trim() : e.Message;
}
