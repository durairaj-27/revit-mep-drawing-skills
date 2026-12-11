// sheets-from-list / create_sheets.cs
// MODIFIES THE MODEL. Run in "modify" mode: first with dryRun=true, then with the returned planId.
// Body of an Execute method with `document` in scope (the bridge wraps it in one transaction); returns a string.

// ===== INPUTS (fill in before running) =====
// One row per sheet: { number, name, view (optional, exact name), legend (optional, exact name) }
// Fill from the user's text or Excel list. Leave view/legend "" to match automatically.
var SHEETS = new List<string[]> {
    new[] { "X-101", "Heating, Level 1", "", "" },
};
string TITLEBLOCK = "";             // "Family : Type"; "" = the one used on most existing sheets
string REFERENCE_SHEET = "";        // sheet number to copy title block settings (size, switches) from; "" = first existing sheet with this title block and a plan on it
string VIEW_VP_TYPE = "";           // viewport type for plan views; "" = most used for views on existing sheets
string LEGEND_VP_TYPE = "";         // viewport type for legends;    "" = most used for legends on existing sheets
double LEGEND_FROM_RIGHT_MM = 200;  // legend box left edge = title block right edge - this
double LEGEND_FROM_TOP_MM = 2;      // legend box top edge  = title block top edge - this
double RIGHT_COLUMN_MM = 205;       // width kept free at the right for legend / schedules / title block text
double MARGIN_MM = 10;              // margin around the drawing area
// ===========================================

// discipline keywords (EN / DA / NO) -> discipline code. Longest keywords are tested first.
var KEYWORDS = new Dictionary<string, string> {
    { "domestic water", "53" }, { "brugsvand", "53" }, { "tappevann", "53" },
    { "heating", "56" }, { "varme", "56" },
    { "sewage", "50" }, { "afløb", "50" }, { "avløp", "50" },
    { "drainage", "52" }, { "regnvand", "52" }, { "overvann", "52" },
    { "vvs", "ALL" },
};
string[] LEGEND_EXCLUDE = { "automatic", "diagram", "section", "apartments", "roof", "(in use)", "udvidet" };

Func<double, double> ft = v => UnitUtils.ConvertToInternalUnits(v, UnitTypeId.Millimeters);
Func<double, double> mm = v => Math.Round(UnitUtils.ConvertFromInternalUnits(v, UnitTypeId.Millimeters));
var sb = new System.Text.StringBuilder();

// ---- lookups ----
var allViews = new FilteredElementCollector(document).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate).ToList();
var legends = allViews.Where(v => v.ViewType == ViewType.Legend).ToList();
var plans = allViews.OfType<ViewPlan>().Where(v => v.ViewType == ViewType.FloorPlan).ToList();
var levels = new FilteredElementCollector(document).OfClass(typeof(Level)).Cast<Level>().ToList();
var sheets = new FilteredElementCollector(document).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().ToList();
var templates = new FilteredElementCollector(document).OfClass(typeof(View)).Cast<View>().Where(v => v.IsTemplate).ToList();
var placedViewIds = new HashSet<long>(sheets.SelectMany(s => s.GetAllPlacedViews()).Select(id => id.Value));

// title block
var tbTypes = new FilteredElementCollector(document).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsElementType().Cast<FamilySymbol>().ToList();
FamilySymbol tbType;
if (TITLEBLOCK != "") tbType = tbTypes.FirstOrDefault(t => (t.FamilyName + " : " + t.Name) == TITLEBLOCK);
else tbType = new FilteredElementCollector(document).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().Cast<FamilyInstance>()
        .GroupBy(i => i.Symbol.Id.Value).OrderByDescending(g => g.Count()).Select(g => g.First().Symbol).FirstOrDefault();
if (tbType == null) return "STOP: title block '" + TITLEBLOCK + "' not found (or no sheets to take a default from). Ask the user.";

// reference title block: its non-text instance parameters (sheet size, yes/no switches) are copied to new sheets
Func<ViewSheet, FamilyInstance> tbOf = s => new FilteredElementCollector(document, s.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).FirstElement() as FamilyInstance;
// default: a sheet with this title block that already holds a discipline plan (template SV_<nn>_Plan_*), else any plan
Func<ViewSheet, int> refScore = s => {
    var t = tbOf(s); if (t == null || t.Symbol.Id != tbType.Id) return 0;
    var placed = s.GetAllPlacedViews().Select(id => document.GetElement(id) as View).Where(v => v != null && v.ViewType == ViewType.FloorPlan).ToList();
    if (placed.Any(v => v.ViewTemplateId != ElementId.InvalidElementId && document.GetElement(v.ViewTemplateId).Name.StartsWith("SV_") && document.GetElement(v.ViewTemplateId).Name.Contains("_Plan_"))) return 2;
    return placed.Count > 0 ? 1 : 0;
};
var refSheet = REFERENCE_SHEET != ""
    ? sheets.FirstOrDefault(s => s.SheetNumber == REFERENCE_SHEET)
    : sheets.Where(s => refScore(s) > 0).OrderByDescending(s => refScore(s)).ThenBy(s => s.SheetNumber).FirstOrDefault();
var refTb = refSheet != null ? tbOf(refSheet) : null;
var refParams = new List<Parameter>();
if (refTb != null) foreach (Parameter p in refTb.Parameters)
    if (!p.IsReadOnly && (p.StorageType == StorageType.Integer || p.StorageType == StorageType.Double)) refParams.Add(p);
sb.AppendLine("reference sheet for title block settings: " + (refSheet != null ? refSheet.SheetNumber + " (" + refParams.Count + " parameters)" : "none - title block defaults used"));

// viewport types (default = most used on existing sheets)
var vps = new FilteredElementCollector(document).OfClass(typeof(Viewport)).Cast<Viewport>().ToList();
Func<bool, string, ElementId> vpType = (forLegend, name) => {
    if (name != "") { var t = new FilteredElementCollector(document).OfClass(typeof(ElementType)).Cast<ElementType>().FirstOrDefault(x => x.FamilyName == "Viewport" && x.Name == name); return t != null ? t.Id : null; }
    var g = vps.Where(v => { var w = document.GetElement(v.ViewId) as View; return w != null && w.ViewType == (forLegend ? ViewType.Legend : ViewType.FloorPlan); })
        .GroupBy(v => v.GetTypeId().Value).OrderByDescending(x => x.Count()).FirstOrDefault();
    return g != null ? g.First().GetTypeId() : null;
};
var viewVpType = vpType(false, VIEW_VP_TYPE);
var legendVpType = vpType(true, LEGEND_VP_TYPE);
sb.AppendLine("title block: " + tbType.FamilyName + " : " + tbType.Name
    + " | view viewport: " + (viewVpType != null ? document.GetElement(viewVpType).Name : "default")
    + " | legend viewport: " + (legendVpType != null ? document.GetElement(legendVpType).Name : "default"));

// discipline template for a code
Func<string, View> discTemplate = code => code == "ALL"
    ? templates.FirstOrDefault(t => t.Name == "SV_Plan_VVS")
    : templates.FirstOrDefault(t => t.ViewType == ViewType.FloorPlan && t.Name.StartsWith("SV_" + code + "_Plan_"));

int made = 0, skipped = 0;
foreach (var row in SHEETS)
{
    string num = row[0].Trim(), name = row[1].Trim(), viewName = row.Length > 2 ? row[2].Trim() : "", legendName = row.Length > 3 ? row[3].Trim() : "";
    string tag = num + " " + name + ": ";
    if (sheets.Any(s => s.SheetNumber == num)) { sb.AppendLine("SKIP " + tag + "sheet number already exists"); skipped++; continue; }

    // --- find the view ---
    View view = null; string code = null;
    string lname = name.ToLower();
    var codes = KEYWORDS.OrderByDescending(k => k.Key.Length).Where(k => lname.Contains(k.Key)).Select(k => k.Value).Distinct().ToList();
    if (codes.Count == 1) code = codes[0];
    if (viewName != "")
    {
        view = allViews.FirstOrDefault(v => v.Name == viewName);
        if (view == null) { sb.AppendLine("SKIP " + tag + "view '" + viewName + "' not found"); skipped++; continue; }
    }
    else
    {
        if (code == null) { sb.AppendLine("SKIP " + tag + (codes.Count == 0 ? "no discipline word in the name" : "more than one discipline in the name") + " - give the view name"); skipped++; continue; }
        var lvl = levels.Where(l => lname.Contains(l.Name.ToLower())).OrderByDescending(l => l.Name.Length).FirstOrDefault();
        if (lvl == null) { sb.AppendLine("SKIP " + tag + "no level name found in the sheet name - give the view name"); skipped++; continue; }
        var t = discTemplate(code);
        var cands = plans.Where(p => p.GenLevel != null && p.GenLevel.Id == lvl.Id && t != null && p.ViewTemplateId == t.Id && !placedViewIds.Contains(p.Id.Value)).ToList();
        if (cands.Count > 1)
        {   // prefer the view whose name contains the discipline word used in the sheet name
            var word = KEYWORDS.OrderByDescending(k => k.Key.Length).First(k => lname.Contains(k.Key)).Key;
            var byWord = cands.Where(p => p.Name.ToLower().Contains(word)).ToList();
            if (byWord.Count >= 1) cands = byWord;
        }
        if (cands.Count != 1) { sb.AppendLine("SKIP " + tag + (cands.Count == 0 ? "no unplaced view" : cands.Count + " matching views") + " for discipline " + code + " on " + lvl.Name + " - give the view name"); skipped++; continue; }
        view = cands[0];
    }
    if (placedViewIds.Contains(view.Id.Value)) { sb.AppendLine("SKIP " + tag + "view '" + view.Name + "' is already on a sheet"); skipped++; continue; }

    // --- find the legend ---
    View legend = null;
    if (legendName != "")
    {
        legend = legends.FirstOrDefault(l => l.Name == legendName);
        if (legend == null) sb.AppendLine("WARN " + tag + "legend '" + legendName + "' not found - sheet made without legend");
    }
    else if (code != null && code != "ALL")
    {
        var lc = legends.Where(l => l.Name.StartsWith(code + "_") && l.Name.EndsWith("_" + view.Scale)
                                 && !LEGEND_EXCLUDE.Any(x => l.Name.ToLower().Contains(x))).ToList();
        if (lc.Count > 1 && lc.Any(l => l.Name.ToLower().Contains("plan"))) lc = lc.Where(l => l.Name.ToLower().Contains("plan")).ToList();
        if (lc.Count == 1) legend = lc[0];
        else sb.AppendLine("WARN " + tag + (lc.Count == 0 ? "no legend found" : "legend not clear: " + string.Join(" / ", lc.Select(l => l.Name))) + " - ask the user; sheet made without legend");
    }

    // --- sheet + title block ---
    var sheet = ViewSheet.Create(document, tbType.Id);
    sheet.SheetNumber = num; sheet.Name = name;
    document.Regenerate();
    var tb = tbOf(sheet);
    foreach (var rp in refParams)
    {
        var np = tb.LookupParameter(rp.Definition.Name);
        if (np == null || np.IsReadOnly || np.StorageType != rp.StorageType) continue;
        if (rp.StorageType == StorageType.Integer) np.Set(rp.AsInteger()); else np.Set(rp.AsDouble());
    }
    document.Regenerate();
    var bb = tb.get_BoundingBox(sheet);

    // --- view: centre of the drawing area ---
    double x0 = bb.Min.X + ft(MARGIN_MM), x1 = bb.Max.X - ft(RIGHT_COLUMN_MM), y0 = bb.Min.Y + ft(MARGIN_MM), y1 = bb.Max.Y - ft(MARGIN_MM);
    var vp = Viewport.Create(document, sheet.Id, view.Id, new XYZ((x0 + x1) / 2, (y0 + y1) / 2, 0));
    if (viewVpType != null) vp.ChangeTypeId(viewVpType);
    document.Regenerate();
    var o = vp.GetBoxOutline();
    bool fits = (o.MaximumPoint.X - o.MinimumPoint.X) <= (x1 - x0) && (o.MaximumPoint.Y - o.MinimumPoint.Y) <= (y1 - y0);
    string res = "MADE " + tag + "sheet " + mm(bb.Max.X - bb.Min.X) + "x" + mm(bb.Max.Y - bb.Min.Y) + " | view " + view.Name
        + " " + mm(o.MaximumPoint.X - o.MinimumPoint.X) + "x" + mm(o.MaximumPoint.Y - o.MinimumPoint.Y) + " in area " + mm(x1 - x0) + "x" + mm(y1 - y0)
        + (fits ? "" : " (WARN: larger than the drawing area - crop the view or use a bigger title block)");

    // --- legend: top-right ---
    if (legend != null)
    {
        var lv = Viewport.Create(document, sheet.Id, legend.Id, new XYZ(bb.Max.X - ft(LEGEND_FROM_RIGHT_MM), bb.Max.Y - ft(LEGEND_FROM_TOP_MM), 0));
        if (legendVpType != null) lv.ChangeTypeId(legendVpType);
        document.Regenerate();
        var lo = lv.GetBoxOutline();
        var target = new XYZ(bb.Max.X - ft(LEGEND_FROM_RIGHT_MM), bb.Max.Y - ft(LEGEND_FROM_TOP_MM), 0);
        lv.SetBoxCenter(lv.GetBoxCenter() + (target - new XYZ(lo.MinimumPoint.X, lo.MaximumPoint.Y, 0)));
        res += " | legend " + legend.Name;
    }
    placedViewIds.Add(view.Id.Value);
    sb.AppendLine(res); made++;
}
sb.AppendLine("sheets made=" + made + " | skipped=" + skipped);
return sb.ToString();
