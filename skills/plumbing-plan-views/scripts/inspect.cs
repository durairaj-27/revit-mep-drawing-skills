// plumbing-plan-views / inspect.cs
// READ-ONLY. Run in "query" mode. Body of an Execute method with `document` in scope; returns a string.

// ===== INPUTS =====
string[] DISCIPLINES = { "50", "52", "53", "56" };
string[] SKIP_LEVEL_PREFIXES = { "WORK", "REF", "TEMP" };
string COMBINED_TEMPLATE = "SV_Plan_VVS";
string COMBINED_SOURCE = "SV_Plan_Domestic water & Drainage";
string FOLDER_PARAM = "ViewFolder_CW";
string SUBFOLDER_PARAM = "ViewSubfolder_CW";
// ==================

var sb = new System.Text.StringBuilder();
var allViews = new FilteredElementCollector(document).OfClass(typeof(View)).Cast<View>().ToList();
var planTemplates = allViews.Where(v => v.IsTemplate && v.ViewType == ViewType.FloorPlan).ToList();
var vfts = new FilteredElementCollector(document).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
    .Where(t => t.ViewFamily == ViewFamily.FloorPlan).ToList();
var plans = allViews.OfType<ViewPlan>().Where(v => !v.IsTemplate).ToList();
Func<Element, string> folder = e => {
    var a = e.LookupParameter(FOLDER_PARAM); var b = e.LookupParameter(SUBFOLDER_PARAM);
    return (a != null ? a.AsString() : "-") + " / " + (b != null ? b.AsString() : "-");
};

sb.AppendLine("== LEVELS (elevation mm)");
var levels = new FilteredElementCollector(document).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ToList();
if (levels.Count == 0) return "STOP: the host model has no levels.";
foreach (var l in levels)
{
    bool skip = SKIP_LEVEL_PREFIXES.Any(p => l.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    double mm = Math.Round(UnitUtils.ConvertFromInternalUnits(l.Elevation, UnitTypeId.Millimeters));
    sb.AppendLine((skip ? "  skip  " : "  use   ") + l.Name + " | " + mm);
}

sb.AppendLine("== DISCIPLINE TEMPLATES AND VIEW TYPES");
foreach (var d in DISCIPLINES)
{
    var t = planTemplates.FirstOrDefault(v => v.Name.StartsWith("SV_" + d + "_Plan_"));
    var ty = vfts.FirstOrDefault(v => v.Name.StartsWith("Sheet View - " + d + "_"));
    sb.AppendLine("  " + d + " | template=" + (t != null ? t.Name + " [" + folder(t) + "]" : "MISSING - ask user")
        + " | type=" + (ty != null ? ty.Name : "missing - will be created"));
}

var comb = planTemplates.FirstOrDefault(v => v.Name == COMBINED_TEMPLATE);
var src = planTemplates.FirstOrDefault(v => v.Name == COMBINED_SOURCE);
sb.AppendLine("== COMBINED: " + (comb != null ? "exists [" + folder(comb) + "]" : "will be created from " + (src != null ? src.Name : "the 53 template")));

sb.AppendLine("== WORKING VIEW CANDIDATES");
foreach (var t in planTemplates.Where(v => v.Name.StartsWith("DV_Plan_"))) sb.AppendLine("  template: " + t.Name);
foreach (var t in vfts.Where(v => v.Name.StartsWith("Design View"))) sb.AppendLine("  type: " + t.Name);

sb.AppendLine("== FOLDER PARAMETERS: " + FOLDER_PARAM + "=" + (planTemplates.Any(v => v.LookupParameter(FOLDER_PARAM) != null) ? "found" : "not found")
    + ", " + SUBFOLDER_PARAM + "=" + (planTemplates.Any(v => v.LookupParameter(SUBFOLDER_PARAM) != null) ? "found" : "not found"));

sb.AppendLine("== EXISTING SV_/WV_ PLAN VIEWS");
foreach (var v in plans.Where(v => v.Name.StartsWith("SV_") || v.Name.StartsWith("WV_")).OrderBy(v => v.Name))
    sb.AppendLine("  " + v.Name + " | " + (v.GenLevel != null ? v.GenLevel.Name : "-") + " | "
        + (v.ViewTemplateId != ElementId.InvalidElementId ? document.GetElement(v.ViewTemplateId).Name : "no template"));
return sb.ToString();
