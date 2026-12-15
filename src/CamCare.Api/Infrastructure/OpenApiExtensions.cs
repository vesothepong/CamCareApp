namespace CamCare.Api.Infrastructure;

/// <summary>API documentation. Only switched on in development so the production API does not describe itself publicly.</summary>
public static class OpenApiExtensions
{
    public static IServiceCollection AddOpenApiDocs(this IServiceCollection services)
    {
        services.AddOpenApi();
        return services;
    }

    public static WebApplication UseOpenApiDocs(this WebApplication app)
    {
        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi().AllowAnonymous();
            app.UseSwaggerUI(options => options.SwaggerEndpoint("/openapi/v1.json", "CamCare API v1"));
        }

        return app;
    }
}
