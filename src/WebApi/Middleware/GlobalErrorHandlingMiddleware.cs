using System.Text.Json;

namespace TransitRouting.WebApi.Middleware;

/// <summary>
/// Middleware global de manejo de errores: convierte excepciones en respuestas
/// JSON RFC7807-like sin filtrar stack traces al cliente, y las registra en logs.
/// </summary>
public sealed class GlobalErrorHandlingMiddleware(
    RequestDelegate next,
    ILogger<GlobalErrorHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (InvalidOperationException ex)
        {
            // Errores de dominio esperables (datos faltantes, invariantes).
            logger.LogWarning(ex, "Error de validación en {Path}", context.Request.Path);
            await WriteProblemAsync(context, StatusCodes.Status422UnprocessableEntity, "validation_error", ex.Message);
        }
        catch (ArgumentException ex)
        {
            logger.LogWarning(ex, "Petición mal formada en {Path}", context.Request.Path);
            await WriteProblemAsync(context, StatusCodes.Status400BadRequest, "bad_request", ex.Message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error no manejado en {Path}", context.Request.Path);
            await WriteProblemAsync(
                context,
                StatusCodes.Status500InternalServerError,
                "internal_error",
                "Ocurrió un error interno. Reintente o contacte al operador.");
        }
    }

    private static async Task WriteProblemAsync(HttpContext context, int status, string code, string detail)
    {
        if (context.Response.HasStarted)
            throw new InvalidOperationException("No se puede escribir la respuesta de error: la respuesta ya comenzó.", inner: null);

        context.Response.Clear();
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";

        var payload = new
        {
            type = $"https://transit.local/errors/{code}",
            title = status switch
            {
                StatusCodes.Status400BadRequest => "Petición inválida",
                StatusCodes.Status422UnprocessableEntity => "Entidad no procesable",
                _ => "Error interno"
            },
            status,
            detail,
            traceId = context.TraceIdentifier
        };

        await context.Response.WriteAsync(JsonSerializer.Serialize(payload));
    }
}
