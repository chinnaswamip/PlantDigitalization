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
            var errors = new List<(string Member, string Message)>();
            Validate(arg, "", errors, depth: 0);
            if (errors.Count == 0) continue;
            return Results.ValidationProblem(errors.GroupBy(x => x.Member).ToDictionary(g => g.Key, g => g.Select(x => x.Message).ToArray()));
        }
        return await next(context);
    }

    /// <summary>Validates the object, then every nested model and every model in a list property (to a sane depth).</summary>
    private static void Validate(object model, string prefix, List<(string, string)> errors, int depth)
    {
        if (depth > 4) return;
        var results = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
        System.ComponentModel.DataAnnotations.Validator.TryValidateObject(model, new System.ComponentModel.DataAnnotations.ValidationContext(model), results, validateAllProperties: true);
        foreach (var r in results)
            foreach (var m in r.MemberNames.DefaultIfEmpty(""))
                errors.Add((prefix + Camel(m), r.ErrorMessage ?? "Invalid value."));

        foreach (var prop in model.GetType().GetProperties())
        {
            if (prop.GetIndexParameters().Length > 0) continue;
            var value = prop.GetValue(model);
            if (value is null || value is string) continue;
            var name = prefix + Camel(prop.Name);
            if (IsModel(value.GetType())) Validate(value, name + ".", errors, depth + 1);
            else if (value is System.Collections.IEnumerable list)
            {
                var i = 0;
                foreach (var item in list)
                {
                    if (item is not null && IsModel(item.GetType())) Validate(item, $"{name}[{i}].", errors, depth + 1);
                    if (++i > 1000) break;
                }
            }
        }
    }

    /// <summary>
    /// Request models are our own records (every request body in the portal is a record). Services, DbContexts and
    /// framework types (HttpContext, IFormFile) are never inspected.
    /// </summary>
    private static bool IsModel(Type t) =>
        t.IsClass && t.Namespace?.StartsWith("PlantDigitalization.", StringComparison.Ordinal) == true
        && t.GetMethod("<Clone>$") is not null;

    private static string Camel(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];
}
