using Microsoft.Extensions.Options;
using Owlos.Application;

namespace Owlos.Server.Startup;

/// <summary>Why the server did not start, said plainly on the console.</summary>
internal static class StartFailure
{
    public static void Print(Exception e)
    {
        Console.Error.WriteLine("OWLOS does not start:");
        foreach (string problem in Problems(e))
        {
            Console.Error.WriteLine("  - " + problem);
        }
    }

    private static IEnumerable<string> Problems(Exception e)
    {
        if (e is AggregateException all)
        {
            return all.InnerExceptions.SelectMany(Problems);
        }

        if (e is OptionsValidationException settings)
        {
            return settings.Failures;
        }

        if (e is StartRefusedException refused)
        {
            return new[] { refused.Message };
        }

        return new[] { e.ToString() };
    }
}
