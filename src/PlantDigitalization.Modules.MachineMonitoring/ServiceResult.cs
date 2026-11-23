namespace PlantDigitalization.Modules.MachineMonitoring;

/// <summary>Outcome of an admin operation: the saved value, or field errors, or a conflict.</summary>
public sealed class ServiceResult<T>
{
    public T? Value { get; private init; }
    public Dictionary<string, string[]> Errors { get; private init; } = new();
    public bool NotFound { get; private init; }
    public bool Conflict { get; private init; }
    public bool Ok => Errors.Count == 0 && !NotFound && !Conflict;

    public static ServiceResult<T> Success(T value) => new() { Value = value };
    public static ServiceResult<T> Invalid(Dictionary<string, string[]> errors) => new() { Errors = errors };
    public static ServiceResult<T> Invalid(string field, string message) => new() { Errors = new() { [field] = new[] { message } } };
    public static ServiceResult<T> Missing() => new() { NotFound = true };
    public static ServiceResult<T> Stale() => new() { Conflict = true };
}

internal sealed class ErrorBag
{
    private readonly Dictionary<string, List<string>> _errors = new();
    public void Add(string field, string message)
    {
        if (!_errors.TryGetValue(field, out var list)) _errors[field] = list = new();
        list.Add(message);
    }
    public bool Any => _errors.Count > 0;
    public Dictionary<string, string[]> ToDictionary() => _errors.ToDictionary(e => e.Key, e => e.Value.ToArray());
}
