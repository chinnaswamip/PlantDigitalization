using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PlantDigitalization.Modules.Production.Data;

namespace PlantDigitalization.Demo;

/// <summary>
/// Punjabi (Gurmukhi) names of the demo plant's downtime reasons, reject reasons and check sheet lines, for the
/// operators who read Punjabi. Filled in where still empty; a name someone has changed is kept.
/// To be read over by a Punjabi speaker at the plant before operators use it.
/// </summary>
public static class DemoPunjabi
{
    public static readonly Dictionary<string, string> DowntimeReasons = new()
    {
        ["BRK-MEC"] = "ਮਸ਼ੀਨ ਖ਼ਰਾਬ – ਮਕੈਨੀਕਲ",
        ["BRK-ELE"] = "ਮਸ਼ੀਨ ਖ਼ਰਾਬ – ਬਿਜਲੀ / ਕੰਟਰੋਲਰ",
        ["BRK-HYD"] = "ਮਸ਼ੀਨ ਖ਼ਰਾਬ – ਹਾਈਡ੍ਰੌਲਿਕ / ਕੂਲੈਂਟ",
        ["TOOL"] = "ਟੂਲ ਬਦਲਣਾ (ਹੌਬ / ਕਟਰ / ਇਨਸਰਟ)",
        ["SETUP"] = "ਜੌਬ ਸੈੱਟਅਪ / ਬਦਲੀ",
        ["QC-WAIT"] = "ਪਹਿਲੇ ਪੀਸ ਦੀ ਮਨਜ਼ੂਰੀ ਦੀ ਉਡੀਕ",
        ["QC-REWORK"] = "ਕੁਆਲਿਟੀ ਸਮੱਸਿਆ / ਰੀਵਰਕ",
        ["MAT"] = "ਮਟੀਰੀਅਲ / ਬਲੈਂਕ ਨਹੀਂ ਹਨ",
        ["CRANE"] = "ਕਰੇਨ / ਹੈਂਡਲਿੰਗ ਦੀ ਉਡੀਕ",
        ["OPR"] = "ਆਪਰੇਟਰ ਮੌਜੂਦ ਨਹੀਂ",
        ["POWER"] = "ਬਿਜਲੀ / ਹਵਾ ਦੀ ਸਪਲਾਈ ਬੰਦ",
        ["PM"] = "ਨਿਯਮਿਤ ਮੇਨਟੇਨੈਂਸ (PM)",
        ["NOPLAN"] = "ਉਤਪਾਦਨ ਯੋਜਨਾ ਨਹੀਂ",
        ["MEET"] = "ਮੀਟਿੰਗ / ਟ੍ਰੇਨਿੰਗ",
    };

    public static readonly Dictionary<string, string> RejectReasons = new()
    {
        ["DIM"] = "ਮਾਪ ਟੋਲਰੈਂਸ ਤੋਂ ਬਾਹਰ",
        ["PROFILE"] = "ਪ੍ਰੋਫਾਈਲ / ਲੀਡ ਗ਼ਲਤ",
        ["RUNOUT"] = "ਰਨਆਊਟ ਵੱਧ",
        ["BURR"] = "ਦੰਦਾਂ 'ਤੇ ਬਰ / ਡੈਂਟ",
        ["SURF"] = "ਸਤ੍ਹਾ ਖ਼ਰਾਬ / ਚੈਟਰ ਦੇ ਨਿਸ਼ਾਨ",
        ["BURN"] = "ਗ੍ਰਾਈਂਡਿੰਗ ਬਰਨ",
        ["SETUP"] = "ਸੈੱਟਅਪ / ਪਹਿਲਾ ਪੀਸ",
        ["MAT"] = "ਮਟੀਰੀਅਲ / ਬਲੈਂਕ ਵਿੱਚ ਨੁਕਸ",
        ["HANDLE"] = "ਹੈਂਡਲਿੰਗ ਵਿੱਚ ਨੁਕਸਾਨ",
    };

    public static readonly Dictionary<string, string> CheckSheets = new()
    {
        [DemoCheckSheets.ShiftCheck] = "ਸ਼ਿਫ਼ਟ ਸ਼ੁਰੂ – ਮਸ਼ੀਨ ਜਾਂਚ",
        [DemoCheckSheets.GearInspection] = "ਗੀਅਰ ਜਾਂਚ (ਚੱਲਦੇ ਕੰਮ ਦੌਰਾਨ)",
    };

    public static readonly Dictionary<string, string> CheckLines = new()
    {
        ["Lubrication oil level within the marks"] = "ਲੁਬਰੀਕੇਸ਼ਨ ਤੇਲ ਦਾ ਪੱਧਰ ਨਿਸ਼ਾਨਾਂ ਦੇ ਵਿਚਕਾਰ",
        ["Coolant concentration"] = "ਕੂਲੈਂਟ ਦੀ ਗਾੜ੍ਹਤਾ",
        ["Hydraulic pressure"] = "ਹਾਈਡ੍ਰੌਲਿਕ ਦਬਾਅ",
        ["Guards and door interlocks working"] = "ਗਾਰਡ ਅਤੇ ਦਰਵਾਜ਼ੇ ਦੇ ਇੰਟਰਲਾਕ ਠੀਕ ਕੰਮ ਕਰ ਰਹੇ",
        ["Emergency stop tested"] = "ਐਮਰਜੈਂਸੀ ਸਟਾਪ ਜਾਂਚਿਆ",
        ["Hob / cutter / insert condition"] = "ਹੌਬ / ਕਟਰ / ਇਨਸਰਟ ਦੀ ਹਾਲਤ",
        ["Work area clean, no oil or chips on the floor (5S)"] = "ਕੰਮ ਵਾਲੀ ਥਾਂ ਸਾਫ਼, ਫ਼ਰਸ਼ 'ਤੇ ਤੇਲ ਜਾਂ ਚਿਪਸ ਨਹੀਂ (5S)",
        ["Span over teeth (Wk), deviation"] = "ਦੰਦਾਂ ਉੱਤੇ ਸਪੈਨ (Wk), ਫ਼ਰਕ",
        ["Outside diameter, deviation"] = "ਬਾਹਰੀ ਵਿਆਸ, ਫ਼ਰਕ",
        ["Radial runout (Fr)"] = "ਰੇਡੀਅਲ ਰਨਆਊਟ (Fr)",
        ["Profile and lead within DIN class 8"] = "ਪ੍ਰੋਫਾਈਲ ਅਤੇ ਲੀਡ DIN ਕਲਾਸ 8 ਦੇ ਅੰਦਰ",
        ["No burrs, dents or chatter marks on teeth"] = "ਦੰਦਾਂ 'ਤੇ ਕੋਈ ਬਰ, ਡੈਂਟ ਜਾਂ ਚੈਟਰ ਦਾ ਨਿਸ਼ਾਨ ਨਹੀਂ",
    };

    /// <summary>Fills in the Punjabi names that are still empty.</summary>
    public static async Task EnsureAsync(IServiceProvider sp, CancellationToken ct = default)
    {
        var db = sp.GetRequiredService<ProductionDbContext>();
        foreach (var r in await db.Reasons.Where(r => r.LocalName == null || r.LocalName == "").ToListAsync(ct))
            if (DowntimeReasons.TryGetValue(r.Code, out var pa)) r.LocalName = pa;
        foreach (var r in await db.RejectReasons.Where(r => r.LocalName == null || r.LocalName == "").ToListAsync(ct))
            if (RejectReasons.TryGetValue(r.Code, out var pa)) r.LocalName = pa;
        foreach (var t in await db.CheckTemplates.Where(t => t.LocalName == null || t.LocalName == "").ToListAsync(ct))
            if (CheckSheets.TryGetValue(t.Code, out var pa)) t.LocalName = pa;
        foreach (var i in await db.CheckItems.Where(i => i.LocalText == null || i.LocalText == "").ToListAsync(ct))
            if (CheckLines.TryGetValue(i.Text, out var pa)) i.LocalText = pa;
        await db.SaveChangesAsync(ct);
    }
}
