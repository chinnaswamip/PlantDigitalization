using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace PlantDigitalization.Platform.Contracts;

public static class PermissionEndpointExtensions
{
    /// <summary>Policies named "perm:&lt;key&gt;" are built on demand by the core.</summary>
    public const string PolicyPrefix = "perm:";

    /// <summary>The one guard: the endpoint needs this permission in at least one plant. Records are then checked by scope.</summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(PolicyPrefix + permission);

    /// <summary>The endpoint needs at least one of these permissions.</summary>
    public static TBuilder RequireAnyPermission<TBuilder>(this TBuilder builder, params string[] permissions)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(PolicyPrefix + string.Join('|', permissions));
}

public static class UserExtensions
{
    public static Guid? GetUserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public static string GetUserName(this ClaimsPrincipal user) => user.Identity?.Name ?? "";

    public static string? GetClientIp(this HttpContext http) => http.Connection.RemoteIpAddress?.ToString();
}

/// <summary>Standard answers, so every module says 404 / 400 the same way.</summary>
public static class ModuleResults
{
    /// <summary>Out of scope and missing look the same, so a record's existence is never revealed.</summary>
    public static IResult NotFound() => Results.Problem(statusCode: 404, title: "Not found.");

    public static IResult Invalid(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = new[] { message } });
}

/// <summary>
/// Validates every request object an endpoint receives against its data annotations ([Required], [StringLength],
/// [Range], [RegularExpression], [EmailAddress] ...) before the handler runs, and answers 400 with the field errors.
/// The core puts it on every API group, modules included, so no endpoint can forget it.
/// </summary>
public sealed class ValidationFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        foreach (var arg in context.Arguments)
        {
            if (arg is null || !IsModel(arg.GetType())) continue;
            var results = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
            if (System.ComponentModel.DataAnnotations.Validator.TryValidateObject(arg, new System.ComponentModel.DataAnnotations.ValidationContext(arg), results, validateAllProperties: true))
                continue;
            var errors = results
                .SelectMany(r => (r.MemberNames.Any() ? r.MemberNames : new[] { "" }).Select(m => (Member: Camel(m), Message: r.ErrorMessage ?? "Invalid value.")))
                .GroupBy(x => x.Member)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Message).ToArray());
            return Results.ValidationProblem(errors);
        }
        return await next(context);
    }

    /// <summary>Request models are our own classes and records; framework types (HttpContext, IFormFile, services) are skipped.</summary>
    private static bool IsModel(Type t) =>
        t.IsClass && t != typeof(string) && t.Namespace?.StartsWith("PlantDigitalization.", StringComparison.Ordinal) == true;

    private static string Camel(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];
}
