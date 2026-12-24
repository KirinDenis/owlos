using Microsoft.Extensions.DependencyInjection;
using Owlos.Application;

namespace Owlos.Render;

/// <summary>The screens' painter, for the DI container (Program.cs calls it).</summary>
public static class RenderServices
{
    public static IServiceCollection AddOwlosRender(this IServiceCollection services)
    {
        services.AddSingleton<IScreenPainter, NativeScreenPainter>();
        return services;
    }
}
