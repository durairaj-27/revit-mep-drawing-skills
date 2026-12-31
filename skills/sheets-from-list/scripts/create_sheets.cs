// sheets-from-list / create_sheets.cs
// MODIFIES THE MODEL. Run in "modify" mode: first with dryRun=true, then with the returned planId.
// Body of an Execute method with `document` in scope (the bridge wraps it in one transaction); returns a string.

// ===== INPUTS (fill in before running) =====
// One row per sheet: { number, name, view (optional, exact name), legend (optional, exact name) }
// Fill from the user's text or Excel list. Leave view/legend "" to match automatically.
var SHEETS = new List<string[]> {
    new[] { "X-101", "Heating, Level 1", "", "" },
};
// Title block - ASK the user. No answer within 60 s -> leave "".
//   "Family : Type" = exactly this type (size + switches copied from a reference sheet that uses it)
//   "Family"        = smallest size of this family that fits the view (types named like "TB 4x2")
//   ""              = smallest fitting size of the size-named family with most types; none -> the title block on most sheets
string TITLEBLOCK = "";
// Sheet sizes allowed for a size-based family, tried in this order (mm). Default: A1, then A0.
// A family without an exact size uses its smallest type that is at least that big.
var SHEET_SIZES_MM = new List<double[]> { new double[] { 840, 594 }, new double[] { 1189, 841 } };
string REFERENCE_SHEET = "";        // only for "Family : Type": sheet to copy title block settings from; "" = automatic
string VIEW_VP_TYPE = "";           // viewport type for plan views; "" = most used for plans on existing sheets
bool TITLE_FROM_SHEET_NAME = true;  // title under the plan = the sheet name (view parameter "Title on Sheet"); a title already filled in is kept
string LEGEND_VP_TYPE = "";         // viewport type for legends;    "" = a type with the title off ("No Title"); none -> most used for legends
double LEGEND_FROM_RIGHT_MM = 200;  // legend box left edge = title block right edge - this (wider legends move left to stay on the sheet)
double LEGEND_FROM_TOP_MM = 2;      // legend box top edge  = title block top edge - this
double RIGHT_COLUMN_MM = 205;       // width kept free at the right for legend / schedules / title block text
double MARGIN_MM = 10;              // margin around the drawing area
double LABEL_SPACE_MM = 20;         // room kept under the view for its title label
double LABEL_OFFSET_X_MM = 3;       // title offset Revit gives a new plan viewport; used to move back a title left of its view
// "all" is the normal choice. The plan's links are hidden while its sheet is made, then shown again (about 10 s per
// sheet with large links); MAX_SHEETS_PER_CALL sheets per call, re-run until "left: 0".
// The other phases lay out sheets again later, or split the work if one sheet still goes past the time limit:
//   "place"    - create the sheets and put the plan + legend on them, no layout; re-run until "left: 0"
//   "position" - pick the title block size, centre the plan, legend top-right (every sheet of SHEETS that exists)
//   "titles"   - fit the view title lines to the text, all sheets of SHEETS in one call
//   "all"      - everything per sheet in one call
string PHASE = "all";
int MAX_SHEETS_PER_CALL = 3;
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
Func<ViewSheet, FamilyInstance> tbOf = s => new FilteredElementCollector(document, s.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).FirstElement() as FamilyInstance;

// ---- title block ----
var tbTypes = new FilteredElementCollector(document).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsElementType().Cast<FamilySymbol>().ToList();
var rx = new System.Text.RegularExpressions.Regex(@"(\d+(?:[.,]\d+)?)\s*[xX]\s*(\d+(?:[.,]\d+)?)");
Func<string, double> num = s => double.Parse(s.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
Func<FamilySymbol, double> sizeKey = t => { var m = rx.Match(t.Name); return m.Success ? num(m.Groups[1].Value) * num(m.Groups[2].Value) : -1; };
FamilySymbol fixedType = null; List<FamilySymbol> sizeTypes = null;
if (TITLEBLOCK.Contains(" : "))
{
    fixedType = tbTypes.FirstOrDefault(t => (t.FamilyName + " : " + t.Name) == TITLEBLOCK);
    if (fixedType == null) return "STOP: title block type '" + TITLEBLOCK + "' not found. Ask the user.";
}
else
{
    string fam = TITLEBLOCK != "" ? TITLEBLOCK
        : tbTypes.Where(t => sizeKey(t) > 0).GroupBy(t => t.FamilyName).OrderByDescending(g => g.Count()).ThenBy(g => g.Key.Length).Select(g => g.Key).FirstOrDefault();
    if (fam != null) sizeTypes = tbTypes.Where(t => t.FamilyName == fam && sizeKey(t) > 0).OrderBy(sizeKey).ThenBy(t => t.Name).ToList();
    if (sizeTypes == null || sizeTypes.Count == 0)
    {
        if (TITLEBLOCK != "") return "STOP: family '" + TITLEBLOCK + "' has no size-named types (like 'TB 4x2'). Ask the user for 'Family : Type'.";
        sizeTypes = null;
        fixedType = new FilteredElementCollector(document).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().Cast<FamilyInstance>()
            .GroupBy(i => i.Symbol.Id.Value).OrderByDescending(g => g.Count()).Select(g => g.First().Symbol).FirstOrDefault();
        if (fixedType == null) return "STOP: no size-named title block family and no existing sheets. Ask the user which title block to use.";
    }
}

// reference title block (fixed type only): its non-text instance parameters (sheet size, yes/no switches) are copied
var refParams = new List<Parameter>();
if (fixedType != null)
{
    Func<ViewSheet, int> refScore = s => {
        var t = tbOf(s); if (t == null || t.Symbol.Id != fixedType.Id) return 0;
        var placed = s.GetAllPlacedViews().Select(id => document.GetElement(id) as View).Where(v => v != null && v.ViewType == ViewType.FloorPlan).ToList();
        if (placed.Any(v => v.ViewTemplateId != ElementId.InvalidElementId && document.GetElement(v.ViewTemplateId).Name.StartsWith("SV_") && document.GetElement(v.ViewTemplateId).Name.Contains("_Plan_"))) return 2;
        return placed.Count > 0 ? 1 : 0;
    };
    var refSheet = REFERENCE_SHEET != "" ? sheets.FirstOrDefault(s => s.SheetNumber == REFERENCE_SHEET)
        : sheets.Where(s => refScore(s) > 0).OrderByDescending(s => refScore(s)).ThenBy(s => s.SheetNumber).FirstOrDefault();
    var refTb = refSheet != null ? tbOf(refSheet) : null;
    if (refTb != null) foreach (Parameter p in refTb.Parameters)
        if (!p.IsReadOnly && (p.StorageType == StorageType.Integer || p.StorageType == StorageType.Double)) refParams.Add(p);
    sb.AppendLine("title block: " + fixedType.FamilyName + " : " + fixedType.Name + " | settings from: " + (refSheet != null ? refSheet.SheetNumber + " (" + refParams.Count + " parameters)" : "none - family defaults"));
}
else sb.AppendLine("title block: " + sizeTypes[0].FamilyName + " - smallest of " + sizeTypes.Count + " sizes that fits each view");

// ---- viewport types (default = most used on existing sheets) ----
var vps = new FilteredElementCollector(document).OfClass(typeof(Viewport)).Cast<Viewport>().ToList();
Func<bool, string, ElementId> vpType = (forLegend, name) => {
    if (name != "") { var t = new FilteredElementCollector(document).OfClass(typeof(ElementType)).Cast<ElementType>().FirstOrDefault(x => x.FamilyName == "Viewport" && x.Name == name); return t != null ? t.Id : null; }
    var g = vps.Where(v => { var w = document.GetElement(v.ViewId) as View; return w != null && w.ViewType == (forLegend ? ViewType.Legend : ViewType.FloorPlan); })
        .GroupBy(v => v.GetTypeId().Value).OrderByDescending(x => x.Count()).FirstOrDefault();
    return g != null ? g.First().GetTypeId() : null;
};
var viewVpType = vpType(false, VIEW_VP_TYPE);
var legendVpType = vpType(true, LEGEND_VP_TYPE);
if (LEGEND_VP_TYPE == "")
{   // legends carry no view title: use a viewport type whose title is switched off (prefer one named "No Title")
    var noTitle = new FilteredElementCollector(document).OfClass(typeof(ElementType)).Cast<ElementType>()
        .Where(x => x.FamilyName == "Viewport" && x.get_Parameter(BuiltInParameter.VIEWPORT_ATTR_SHOW_LABEL)?.AsInteger() == 0)
        .OrderBy(x => x.Name.Equals("No Title", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(x => x.Name.Length).FirstOrDefault();
    if (noTitle != null) legendVpType = noTitle.Id;
    else sb.AppendLine("WARN no viewport type with the title off - legends use the most used legend type");
}
if (viewVpType == null) sb.AppendLine("WARN no plan on a sheet yet to copy the view title type from - Revit's default is used; ask the user which viewport type to use (VIEW_VP_TYPE)");
sb.AppendLine("viewports: plan=" + (viewVpType != null ? document.GetElement(viewVpType).Name : "default") + " | legend=" + (legendVpType != null ? document.GetElement(legendVpType).Name : "default"));

Func<string, View> discTemplate = code => code == "ALL"
    ? templates.FirstOrDefault(t => t.Name == "SV_Plan_VVS")
    : templates.FirstOrDefault(t => t.ViewType == ViewType.FloorPlan && t.Name.StartsWith("SV_" + code + "_Plan_"));

// Hide the links in a plan while it is placed and measured: with large links every size read takes 20-60 s.
// The template is taken off meanwhile (it controls the links' visibility). Returns the action that puts all back.
var linkCat = new ElementId(BuiltInCategory.OST_RvtLinks);
Func<View, Action> hideLinks = v => {
    var t0 = v.ViewTemplateId;
    if (t0 != ElementId.InvalidElementId) v.ViewTemplateId = ElementId.InvalidElementId;
    bool hide = v.CanCategoryBeHidden(linkCat) && !v.GetCategoryHidden(linkCat);
    if (hide) v.SetCategoryHidden(linkCat, true);
    return () => { if (hide) v.SetCategoryHidden(linkCat, false); if (t0 != ElementId.InvalidElementId) v.ViewTemplateId = t0; };
};

int made = 0, skipped = 0, existed = 0;
List<FamilySymbol> sizeOrder = null;   // allowed title block sizes, worked out on the first sheet
Func<FamilySymbol, double[]> estSize = null; // estimated sheet size (width, height) of a size-named type
Func<FamilyInstance, ViewSheet, List<FamilySymbol>> getSizeOrder = (tb0, sh0) => {
    // learn the size module from the current type (e.g. "TB 1x1" = 210 x 297), estimate every type from its name
    var b0 = tb0.get_BoundingBox(sh0); var m0 = rx.Match(tb0.Symbol.Name);
    double U = (b0.Max.X - b0.Min.X) / num(m0.Groups[1].Value), V = (b0.Max.Y - b0.Min.Y) / num(m0.Groups[2].Value);
    Func<FamilySymbol, double[]> est = t => { var mt = rx.Match(t.Name); return new[] { num(mt.Groups[1].Value) * U, num(mt.Groups[2].Value) * V }; };
    estSize = est;
    var order = new List<FamilySymbol>();
    double tol = ft(5);
    foreach (var s in SHEET_SIZES_MM)
    {
        double sw = ft(s[0]), sh = ft(s[1]);
        var exact = sizeTypes.FirstOrDefault(t => { var e = est(t); return Math.Abs(e[0] - sw) < tol && Math.Abs(e[1] - sh) < tol; });
        var pick = exact ?? sizeTypes.Where(t => { var e = est(t); return e[0] >= sw - tol && e[1] >= sh - tol; })
            .OrderBy(t => est(t)[0] * est(t)[1]).FirstOrDefault();
        if (pick != null && !order.Contains(pick)) order.Add(pick);
        sb.AppendLine("size " + s[0] + "x" + s[1] + " -> " + (pick == null ? "none in family" : pick.Name + (exact != null ? "" : " (nearest larger, " + mm(est(pick)[0]) + "x" + mm(est(pick)[1]) + ")")));
    }
    return order.Count > 0 ? order : sizeTypes;   // no allowed size found: smallest that fits
};
// "Title on Sheet" is empty on new views, and Revit then prints the internal view name (SV_...)
Action<View, string> setTitle = (v, text) => {
    var p = v.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION);
    if (TITLE_FROM_SHEET_NAME && p != null && !p.IsReadOnly && string.IsNullOrWhiteSpace(p.AsString())) p.Set(text);
};
Func<Viewport, bool> isLegendVp = v => (document.GetElement(v.ViewId) as View)?.ViewType == ViewType.Legend;
// size of the drawing on paper: the crop region of a cropped view, so things a linked model draws past the
// crop (grid heads, datums) don't push the sheet up a size; uncropped -> the viewport box.
// returns { width, height, how far the viewport box reaches past the crop }
Func<Viewport, double[]> drawSize = vp0 => {
    var v = document.GetElement(vp0.ViewId) as View; var o = vp0.GetBoxOutline();
    double bw = o.MaximumPoint.X - o.MinimumPoint.X, bh = o.MaximumPoint.Y - o.MinimumPoint.Y;
    if (!v.CropBoxActive) return new[] { bw, bh, 0.0 };
    var cb = v.CropBox; double w = (cb.Max.X - cb.Min.X) / v.Scale, h = (cb.Max.Y - cb.Min.Y) / v.Scale;
    return new[] { w, h, Math.Max(0, Math.Max(bw - w, bh - h)) };
};
// put the viewport box centre at (cx, cy); keeps the viewport's Z (its level). Not GetProjectionToSheetTransform:
// in testing it gave points far off the sheet and threw the plan off the sheet.
Action<Viewport, double, double> centreDrawing = (vp0, cx, cy) => {
    var c0 = vp0.GetBoxCenter(); vp0.SetBoxCenter(new XYZ(cx, cy, c0.Z));
};
// legend top-left corner LEGEND_FROM_RIGHT_MM from the right edge, LEGEND_FROM_TOP_MM below the top edge;
// a legend wider than that moves left so it stays inside the sheet (same gap at the right as at the top)
Func<Viewport, BoundingBoxXYZ, string> placeLegend = (lv0, b) => {
    var lo = lv0.GetBoxOutline(); double lw = lo.MaximumPoint.X - lo.MinimumPoint.X;
    double left = Math.Min(b.Max.X - ft(LEGEND_FROM_RIGHT_MM), b.Max.X - ft(LEGEND_FROM_TOP_MM) - lw);
    var target = new XYZ(left, b.Max.Y - ft(LEGEND_FROM_TOP_MM), 0);
    lv0.SetBoxCenter(lv0.GetBoxCenter() + (target - new XYZ(lo.MinimumPoint.X, lo.MaximumPoint.Y, 0)));
    return lw > ft(LEGEND_FROM_RIGHT_MM - LEGEND_FROM_TOP_MM) ? " (legend " + mm(lw) + " mm wide - moved left to stay on the sheet)" : "";
};
Func<double[], string> overhangNote = d => d[2] > ft(10) ? " (NOTE: something outside the crop reaches " + mm(d[2]) + " mm past the drawing - often grid heads from a linked model)" : "";

// ---- phases "position" and "titles": lay out sheets made with PHASE = "place" ----
if (PHASE == "position" || PHASE == "titles")
{
    var mine = SHEETS.Select(r => sheets.FirstOrDefault(s => s.SheetNumber == r[0].Trim())).Where(s => s != null).ToList();
    if (PHASE == "titles")
    {   // title line as long as the title text: shrink every line, one regenerate, measure, set.
        // A title left of its viewport box (Revit keeps the title in place when the box shrinks, e.g. after
        // cropping or hiding linked grids) gets the label offset most of these sheets' plans use, else LABEL_OFFSET_X_MM.
        // Only these sheets' viewports are read: reading every viewport in a model with big links can take minutes.
        var planVps = mine.SelectMany(s => s.GetAllViewports()).Select(id => document.GetElement(id) as Viewport).Where(v => !isLegendVp(v)).ToList();
        double refX = planVps.Select(v => v.LabelOffset.X).Where(x => x >= 0).GroupBy(x => Math.Round(x, 4)).OrderByDescending(g => g.Count()).Select(g => g.Key).DefaultIfEmpty(ft(LABEL_OFFSET_X_MM)).First();
        var fit = new List<Tuple<ViewSheet, Viewport>>();
        foreach (var s in mine) foreach (var id in s.GetAllViewports())
        {
            var v = document.GetElement(id) as Viewport; if (isLegendVp(v)) continue;
            if (v.LabelOffset.X < 0) { sb.AppendLine("TITLE " + s.SheetNumber + ": title was " + mm(-v.LabelOffset.X) + " mm left of the view - moved back"); v.LabelOffset = new XYZ(refX, v.LabelOffset.Y, 0); }
            setTitle(document.GetElement(v.ViewId) as View, s.Name);
            v.LabelLineLength = ft(1); fit.Add(Tuple.Create(s, v));
        }
        document.Regenerate();
        foreach (var f in fit)
        {
            var lab = f.Item2.GetLabelOutline(); f.Item2.LabelLineLength = lab.MaximumPoint.X - lab.MinimumPoint.X;
            var tbb = tbOf(f.Item1)?.get_BoundingBox(f.Item1);
            bool inside = tbb == null || (lab.MinimumPoint.X >= tbb.Min.X && lab.MinimumPoint.X + f.Item2.LabelLineLength <= tbb.Max.X && lab.MinimumPoint.Y >= tbb.Min.Y);
            sb.AppendLine("TITLE " + f.Item1.SheetNumber + ": line " + mm(f.Item2.LabelLineLength) + " mm" + (inside ? "" : " (WARN: title outside the title block)"));
        }
        sb.AppendLine("title lines fitted=" + fit.Count);
        return sb.ToString();
    }
    // 1) title block size: the smallest allowed size the drawing fits (also goes DOWN a size), from the size
    //    estimate, so all sheets share ONE regenerate (each one is slow with big links)
    Func<double, double, double, double, bool> fitsWH = (vw, vh, w, h) => vw <= w - ft(RIGHT_COLUMN_MM) - ft(MARGIN_MM) && vh + ft(LABEL_SPACE_MM) <= h - 2 * ft(MARGIN_MM);
    bool resized = false;
    if (sizeTypes != null) foreach (var s in mine)
    {
        var vp = s.GetAllViewports().Select(id => document.GetElement(id) as Viewport).FirstOrDefault(v => !isLegendVp(v)); if (vp == null) continue;
        var tb = tbOf(s); var d = drawSize(vp);
        double vw = d[0], vh = d[1];
        if (sizeOrder == null) sizeOrder = getSizeOrder(tb, s);
        var pick = sizeOrder.FirstOrDefault(t => { var e = estSize(t); return fitsWH(vw, vh, e[0], e[1]); }) ?? sizeOrder.Last();
        if (tb.Symbol.Id != pick.Id) { tb.ChangeTypeId(pick.Id); resized = true; }
    }
    if (resized) document.Regenerate();
    // 2) centre the plan, legend top-right
    foreach (var s in mine)
    {
        var onSheet = s.GetAllViewports().Select(id => document.GetElement(id) as Viewport).ToList();
        var vp = onSheet.FirstOrDefault(v => !isLegendVp(v)); var lv = onSheet.FirstOrDefault(isLegendVp);
        if (vp == null) { sb.AppendLine("SKIP " + s.SheetNumber + ": no view on the sheet"); continue; }
        var tb = tbOf(s);
        var d = drawSize(vp);
        double vw = d[0], vh = d[1];
        var bb = tb.get_BoundingBox(s); bool fits = fitsWH(vw, vh, bb.Max.X - bb.Min.X, bb.Max.Y - bb.Min.Y);
        double x0 = bb.Min.X + ft(MARGIN_MM), x1 = bb.Max.X - ft(RIGHT_COLUMN_MM), y0 = bb.Min.Y + ft(MARGIN_MM), y1 = bb.Max.Y - ft(MARGIN_MM);
        centreDrawing(vp, (x0 + x1) / 2, (y0 + y1) / 2 + ft(LABEL_SPACE_MM) / 2);
        string res = "POSITIONED " + s.SheetNumber + ": " + tb.Symbol.Name + " " + mm(bb.Max.X - bb.Min.X) + "x" + mm(bb.Max.Y - bb.Min.Y)
            + " | drawing " + mm(vw) + "x" + mm(vh) + (fits ? "" : " (WARN: larger than the drawing area)") + overhangNote(d);
        if (lv != null)
        {
            res += " | legend top-right" + placeLegend(lv, bb);
        }
        sb.AppendLine(res);
    }
    sb.AppendLine("positioned=" + mine.Count + " - next: PHASE = \"titles\"");
    return sb.ToString();
}

int toPlace = SHEETS.Count(r => !sheets.Any(s => s.SheetNumber == r[0].Trim()));
foreach (var row in SHEETS)
{
    if (made >= MAX_SHEETS_PER_CALL) break;
    string sNum = row[0].Trim(), name = row[1].Trim(), viewName = row.Length > 2 ? row[2].Trim() : "", legendName = row.Length > 3 ? row[3].Trim() : "";
    string tag = sNum + " " + name + ": ";
    if (sheets.Any(s => s.SheetNumber == sNum)) { if (PHASE != "place") sb.AppendLine("SKIP " + tag + "sheet number already exists"); skipped++; existed++; continue; }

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
    var sheet = ViewSheet.Create(document, (fixedType ?? sizeTypes[0]).Id);
    sheet.SheetNumber = sNum; sheet.Name = name;
    document.Regenerate();
    var tb = tbOf(sheet);
    foreach (var rp in refParams)
    {
        var np = tb.LookupParameter(rp.Definition.Name);
        if (np == null || np.IsReadOnly || np.StorageType != rp.StorageType) continue;
        if (rp.StorageType == StorageType.Integer) np.Set(rp.AsInteger()); else np.Set(rp.AsDouble());
    }
    document.Regenerate();
    setTitle(view, name);
    var showLinks = hideLinks(view);   // nothing may read the plan's viewport after showLinks()

    if (PHASE == "place")
    {   // plan + legend on the sheet, no layout: "position" and "titles" follow
        var pvp = Viewport.Create(document, sheet.Id, view.Id, XYZ.Zero);
        if (viewVpType != null) pvp.ChangeTypeId(viewVpType);
        if (legend != null) { var plv = Viewport.Create(document, sheet.Id, legend.Id, XYZ.Zero); if (legendVpType != null) plv.ChangeTypeId(legendVpType); }
        showLinks();
        placedViewIds.Add(view.Id.Value); made++;
        sb.AppendLine("PLACED " + tag + "view " + view.Name + (legend != null ? " | legend " + legend.Name : ""));
        continue;
    }

    // --- place the view, then pick the title block size (size-named family) ---
    var vp = Viewport.Create(document, sheet.Id, view.Id, XYZ.Zero);
    if (viewVpType != null) vp.ChangeTypeId(viewVpType);
    document.Regenerate();
    var d = drawSize(vp);
    double vw = d[0], vh = d[1];
    BoundingBoxXYZ bb = null; bool fits = false;
    Func<BoundingBoxXYZ, bool> fitsIn = b => vw <= (b.Max.X - b.Min.X) - ft(RIGHT_COLUMN_MM) - ft(MARGIN_MM)
        && vh + ft(LABEL_SPACE_MM) <= (b.Max.Y - b.Min.Y) - 2 * ft(MARGIN_MM);
    if (sizeTypes != null)
    {
        if (sizeOrder == null) sizeOrder = getSizeOrder(tb, sheet);
        foreach (var st in sizeOrder)
        {
            if (tb.Symbol.Id != st.Id) { tb.ChangeTypeId(st.Id); document.Regenerate(); }
            bb = tb.get_BoundingBox(sheet);
            if (fitsIn(bb)) { fits = true; break; }
        }
    }
    else { bb = tb.get_BoundingBox(sheet); fits = fitsIn(bb); }

    double x0 = bb.Min.X + ft(MARGIN_MM), x1 = bb.Max.X - ft(RIGHT_COLUMN_MM), y0 = bb.Min.Y + ft(MARGIN_MM), y1 = bb.Max.Y - ft(MARGIN_MM);
    // centre view + label space in the drawing area (the label sits under the box)
    centreDrawing(vp, (x0 + x1) / 2, (y0 + y1) / 2 + ft(LABEL_SPACE_MM) / 2);
    // title line as long as the title text: shrink it, measure the label, set it
    vp.LabelLineLength = ft(1);
    document.Regenerate();
    var lab = vp.GetLabelOutline();
    vp.LabelLineLength = lab.MaximumPoint.X - lab.MinimumPoint.X;
    string res = "MADE " + tag + tb.Symbol.FamilyName + " : " + tb.Symbol.Name + " " + mm(bb.Max.X - bb.Min.X) + "x" + mm(bb.Max.Y - bb.Min.Y)
        + " | view " + view.Name + " " + mm(vw) + "x" + mm(vh) + " in area " + mm(x1 - x0) + "x" + mm(y1 - y0)
        + (fits ? "" : " (WARN: larger than the drawing area" + (sizeTypes != null ? " even on the largest size" : "") + " - crop the view or pick a bigger title block)")
        + overhangNote(d);

    // --- legend: top-right ---
    if (legend != null)
    {
        var lv = Viewport.Create(document, sheet.Id, legend.Id, new XYZ(bb.Max.X - ft(LEGEND_FROM_RIGHT_MM), bb.Max.Y - ft(LEGEND_FROM_TOP_MM), 0));
        if (legendVpType != null) lv.ChangeTypeId(legendVpType);
        document.Regenerate();
        res += " | legend " + legend.Name + placeLegend(lv, bb);
    }
    showLinks();
    placedViewIds.Add(view.Id.Value);
    sb.AppendLine(res); made++;
}
int leftToPlace = toPlace - made - (skipped - existed);   // sheets with a problem (SKIP lines) are not "left"
if (PHASE == "place") sb.AppendLine("sheets placed=" + made + " | skipped=" + (skipped - existed) + " | left: " + leftToPlace + (leftToPlace > 0 ? " -> run again" : " -> next: PHASE = \"position\""));
else sb.AppendLine("sheets made=" + made + " | skipped=" + skipped + " | left: " + leftToPlace + (leftToPlace > 0 ? " -> run again" : ""));
return sb.ToString();
