using System.Linq.Expressions;
using System.Reflection;

namespace PlantDigitalization.Platform.Contracts;

/// <summary>A record that belongs to one plant. Every scoped record does.</summary>
public interface IPlantOwned { Guid PlantId { get; } }

/// <summary>A record that belongs to a section of the plant (optional).</summary>
public interface ISectionOwned { Guid? SectionId { get; } }

/// <summary>A record that belongs to a line (optional).</summary>
public interface ILineOwned { Guid? LineId { get; } }

/// <summary>A record created by one user, for the <c>own</c> scope.</summary>
public interface IOwnedByUser { Guid CreatedBy { get; } }

/// <summary>
/// Row-level access for one permission, applied inside the query so an out-of-scope record is never loaded.
/// <list type="number">
/// <item>The plant is the outer boundary: only plants where the user holds the permission.</item>
/// <item>No rules: every record in those plants, except plants where the user's roles require rules (none there).</item>
/// <item>Rules: a record must match every rule type the user has (AND), and any value of each type (OR).</item>
/// </list>
/// A rule type the record cannot be checked against matches nothing, so a mistake denies rather than leaks.
/// </summary>
public sealed class DataScope(
    Guid userId, IReadOnlySet<Guid> plants, IReadOnlySet<Guid> restrictedPlants, IReadOnlyDictionary<string, IReadOnlySet<string>> rules)
{
    public Guid UserId { get; } = userId;
    public IReadOnlySet<Guid> Plants { get; } = plants;
    public IReadOnlySet<Guid> RestrictedPlants { get; } = restrictedPlants;
    public IReadOnlyDictionary<string, IReadOnlySet<string>> Rules { get; } = rules;

    public bool HasRules => Rules.Count > 0;

    /// <summary>Plants in which the user reaches anything at all.</summary>
    public IReadOnlySet<Guid> ReachablePlants => HasRules ? Plants : Plants.Where(p => !RestrictedPlants.Contains(p)).ToHashSet();

    public IReadOnlySet<Guid> GuidValues(string type) =>
        Rules.TryGetValue(type, out var values)
            ? values.Select(v => Guid.TryParse(v, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToHashSet()
            : new HashSet<Guid>();

    /// <summary>Filters a query to the records in scope.</summary>
    /// <param name="moduleRules">Expressions for the module's own scope types, e.g. "machine" → m =&gt; ids.Contains(m.Id).</param>
    public IQueryable<T> Apply<T>(IQueryable<T> query, IReadOnlyDictionary<string, Func<IReadOnlySet<string>, Expression<Func<T, bool>>>>? moduleRules = null)
        where T : class, IPlantOwned
        => query.Where(Predicate(moduleRules));

    public Expression<Func<T, bool>> Predicate<T>(IReadOnlyDictionary<string, Func<IReadOnlySet<string>, Expression<Func<T, bool>>>>? moduleRules = null)
        where T : class, IPlantOwned
    {
        var reachable = ReachablePlants.ToList();
        if (reachable.Count == 0) return _ => false;

        var predicate = PlantIn<T>(reachable);
        if (!HasRules) return predicate;

        foreach (var (type, values) in Rules)
        {
            Expression<Func<T, bool>> rule = type switch
            {
                ScopeTypes.Plant => PlantIn<T>(GuidValues(type).ToList()),
                ScopeTypes.Section when typeof(ISectionOwned).IsAssignableFrom(typeof(T)) => Call<T>(nameof(SectionIn), GuidValues(type).ToList()),
                ScopeTypes.Line when typeof(ILineOwned).IsAssignableFrom(typeof(T)) => Call<T>(nameof(LineIn), GuidValues(type).ToList()),
                ScopeTypes.Own when typeof(IOwnedByUser).IsAssignableFrom(typeof(T)) => Call<T>(nameof(OwnedBy), UserId),
                _ when moduleRules is not null && moduleRules.TryGetValue(type, out var build) => build(values),
                _ => _ => false,
            };
            predicate = And(predicate, rule);
        }
        return predicate;
    }

    /// <summary>Checks one record already in memory, with the same rules.</summary>
    public bool Allows<T>(T record, IReadOnlyDictionary<string, Func<IReadOnlySet<string>, Expression<Func<T, bool>>>>? moduleRules = null)
        where T : class, IPlantOwned => Predicate(moduleRules).Compile()(record);

    // ---- expression helpers (written as generic lambdas so EF Core translates the interface members)

    private static Expression<Func<T, bool>> PlantIn<T>(List<Guid> ids) where T : IPlantOwned => e => ids.Contains(e.PlantId);
    private static Expression<Func<T, bool>> SectionIn<T>(List<Guid> ids) where T : ISectionOwned => e => e.SectionId != null && ids.Contains(e.SectionId.Value);
    private static Expression<Func<T, bool>> LineIn<T>(List<Guid> ids) where T : ILineOwned => e => e.LineId != null && ids.Contains(e.LineId.Value);
    private static Expression<Func<T, bool>> OwnedBy<T>(Guid userId) where T : IOwnedByUser => e => e.CreatedBy == userId;

    private static Expression<Func<T, bool>> Call<T>(string method, object arg) =>
        (Expression<Func<T, bool>>)typeof(DataScope).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(typeof(T)).Invoke(null, new[] { arg })!;

    private static Expression<Func<T, bool>> And<T>(Expression<Func<T, bool>> a, Expression<Func<T, bool>> b)
    {
        var p = a.Parameters[0];
        var body = new Rebind(b.Parameters[0], p).Visit(b.Body)!;
        return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(a.Body, body), p);
    }

    private sealed class Rebind(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
