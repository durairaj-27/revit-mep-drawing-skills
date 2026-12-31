// plumbing-plan-views / create_views.cs
// MODIFIES THE MODEL. Run in "modify" mode: first with dryRun=true, then with the returned planId.
// Body of an Execute method with `document` in scope (the bridge wraps it in one transaction); returns a string.

// ===== INPUTS (fill in before running) =====
string INITIALS = "ABC";                 // REQUIRED: ask whoever runs the skill and wait; no default, never the Revit username
string LANGUAGE = "EN";                  // EN | DA | NO - ASK the user
int SCALE = 100;                         // 1:SCALE - ASK the user, default 1:100
string[] SKIP_LEVEL_PREFIXES = { "WORK", "REF", "TEMP" };
string[] SKIP_LEVELS = { };              // exact level names the user wants left out
string COMBINED_TEMPLATE = "SV_Plan_VVS";
string COMBINED_FOLDER = "VVS";
string COMBINED_SOURCE = "SV_Plan_Domestic water & Drainage"; // copied if COMBINED_TEMPLATE is missing; else the 53 template
string WORK_TEMPLATE = "DV_Plan_NLU";    // design-view template for working views
string WORK_VIEW_TYPE = "Design View - NLU";
string FOLDER_PARAM = "ViewFolder_CW";
string SUBFOLDER_PARAM = "ViewSubfolder_CW";
bool CROP = true;                        // crop new views to grid extents (fallback: model element extents) + margin
double CROP_MARGIN_MM = 2000;            // model distance around the extents
bool HIDE_LINKED_GRIDS = true;           // hide grids that come from linked models; the host model's own grids stay
string LINKED_GRID_FILTER = "Linked grids - hidden";
// ===========================================

string[] DISC = { "50", "52", "53", "56" };
var english = new Dictionary<string, string> { { "50", "Sewage" }, { "52", "Drainage" }, { "53", "Domestic Water" }, { "56", "Heating" }, { "ALL", "VVS" } };
var labels = new Dictionary<string, Dictionary<string, string>> {
    { "EN", english },
    { "DA", new Dictionary<string, string> { { "50", "Afløb" }, { "52", "Regnvand" }, { "53", "Brugsvand" }, { "56", "Varme" }, { "ALL", "VVS" } } },
    { "NO", new Dictionary<string, string> { { "50", "Avløp" }, { "52", "Overvann" }, { "53", "Tappevann" }, { "56", "Varme" }, { "ALL", "VVS" } } },
};
if (!labels.ContainsKey(LANGUAGE.ToUpper())) return "STOP: LANGUAGE must be EN, DA or NO.";
if (string.IsNullOrWhiteSpace(INITIALS) || INITIALS == "ABC") return "STOP: ask the user for their initials and set INITIALS.";
if (SCALE < 1 || SCALE > 24000) return "STOP: SCALE must be the 1:N denominator, e.g. 100 for 1:100.";
var L = labels[LANGUAGE.ToUpper()];
int scaleLocked = 0;
// Set scale unless the view template controls it (then the template's scale wins and we report it).
Action<View> applyScale = v => {
    var sp = v.get_Parameter(BuiltInParameter.VIEW_SCALE_PULLDOWN_METRIC) ?? v.get_Parameter(BuiltInParameter.VIEW_SCALE);
    if (sp != null && !sp.IsReadOnly) v.Scale = SCALE; else scaleLocked++;
};
var sb = new System.Text.StringBuilder();

// ---- look everything up before changing anything ----
var allViews = new FilteredElementCollector(document).OfClass(typeof(View)).Cast<View>().ToList();
var planTemplates = allViews.Where(v => v.IsTemplate && v.ViewType == ViewType.FloorPlan).ToList();
var vfts = new FilteredElementCollector(document).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
    .Where(t => t.ViewFamily == ViewFamily.FloorPlan).ToList();

var tpl = new Dictionary<string, View>();
var vft = new Dictionary<string, ViewFamilyType>();
foreach (var d in DISC)
{
    tpl[d] = planTemplates.FirstOrDefault(v => v.Name.StartsWith("SV_" + d + "_Plan_"));
    if (tpl[d] == null) return "STOP: no plan template starting with SV_" + d + "_Plan_ (" + english[d] + "). Ask the user which template to use.";
    vft[d] = vfts.FirstOrDefault(t => t.Name.StartsWith("Sheet View - " + d + "_"));
}
var donor = DISC.Select(d => vft[d]).FirstOrDefault(t => t != null) ?? vfts.FirstOrDefault(t => t.Name.StartsWith("Sheet View"));
if (donor == null) return "STOP: no 'Sheet View - ...' floor plan view type to copy from.";
var workTpl = planTemplates.FirstOrDefault(v => v.Name == WORK_TEMPLATE);
var workVft = vfts.FirstOrDefault(t => t.Name == WORK_VIEW_TYPE);
if (workTpl == null || workVft == null) return "STOP: working-view template '" + WORK_TEMPLATE + "' or view type '" + WORK_VIEW_TYPE + "' not found. Ask the user which to use.";

var levels = new List<Level>();
foreach (var l in new FilteredElementCollector(document).OfClass(typeof(Level)).Cast<Level>().OrderBy(x => x.Elevation))
{
    if (SKIP_LEVEL_PREFIXES.Any(p => l.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) || SKIP_LEVELS.Contains(l.Name))
    { sb.AppendLine("SKIP level " + l.Name); continue; }
    var twin = levels.FirstOrDefault(x => Math.Abs(x.Elevation - l.Elevation) < 0.003);
    if (twin != null) sb.AppendLine("WARN level " + l.Name + " has the same elevation as " + twin.Name);
    levels.Add(l);
}
if (levels.Count == 0) return "STOP: no usable levels in the host model.";

// ---- missing view types ----
foreach (var d in DISC)
{
    if (vft[d] != null) continue;
    string n = "Sheet View - " + d + "_" + english[d];
    vft[d] = donor.Duplicate(n) as ViewFamilyType;
    sb.AppendLine("CREATED view type " + n + " (copy of " + donor.Name + ")");
}

// ---- combined template ----
View comb = planTemplates.FirstOrDefault(v => v.Name == COMBINED_TEMPLATE);
if (comb == null)
{
    var src = planTemplates.FirstOrDefault(v => v.Name == COMBINED_SOURCE) ?? tpl["53"];
    var ids = ElementTransformUtils.CopyElements(document, new List<ElementId> { src.Id }, document, Transform.Identity, new CopyPasteOptions());
    comb = document.GetElement(ids.First()) as View;
    comb.Name = COMBINED_TEMPLATE;
    sb.AppendLine("CREATED template " + COMBINED_TEMPLATE + " (copy of " + src.Name + ")");
}
var fp = comb.LookupParameter(FOLDER_PARAM);
if (fp != null && !fp.IsReadOnly && fp.AsString() != COMBINED_FOLDER) { fp.Set(COMBINED_FOLDER); sb.AppendLine("SET " + COMBINED_TEMPLATE + " folder = " + COMBINED_FOLDER); }
var visible = new HashSet<long>();
foreach (var d in DISC) foreach (var fid in tpl[d].GetFilters()) if (tpl[d].GetFilterVisibility(fid)) visible.Add(fid.Value);
int switchedOn = 0;
foreach (var fid in comb.GetFilters())
    if (visible.Contains(fid.Value) && !comb.GetFilterVisibility(fid)) { comb.SetFilterVisibility(fid, true); switchedOn++; }
if (switchedOn > 0) sb.AppendLine("SET " + COMBINED_TEMPLATE + ": " + switchedOn + " filters switched on");
// The combined template is the skill's own: leave View Scale to each view, like the discipline templates do.
var combScale = comb.get_Parameter(BuiltInParameter.VIEW_SCALE_PULLDOWN_METRIC);
var combNc = comb.GetNonControlledTemplateParameterIds();
if (combScale != null && comb.GetTemplateParameterIds().Contains(combScale.Id) && !combNc.Contains(combScale.Id))
{ combNc.Add(combScale.Id); comb.SetNonControlledTemplateParameterIds(combNc); sb.AppendLine("SET " + COMBINED_TEMPLATE + ": View Scale left to each view"); }
tpl["ALL"] = comb;
vft["ALL"] = vft["53"];

// ---- linked grids off: a view filter in the sheet-view templates ----
// The API can't switch off a category inside a link (RevitLinkGraphicsSettings has no category settings),
// but a host view filter also applies to linked elements. Rule: a grid whose IfcGUID is not one of the host
// grids' IfcGUIDs comes from a link -> hidden. (Type name is not enough: links often use the host's grid type.)
if (HIDE_LINKED_GRIDS)
{
    var gridCat = new ElementId(BuiltInCategory.OST_Grids);
    var hostGrids = new FilteredElementCollector(document).OfClass(typeof(Grid)).Cast<Grid>().ToList();
    var guids = hostGrids.Select(g => g.get_Parameter(BuiltInParameter.IFC_GUID)?.AsString()).Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
    if (hostGrids.Count == 0) sb.AppendLine("WARN host model has no grids of its own - linked grids left visible (they are the only grids)");
    else
    {
        if (guids.Count < hostGrids.Count) sb.AppendLine("WARN " + (hostGrids.Count - guids.Count) + " host grid(s) have no IfcGUID and will be hidden too - tell the user");
        var rules = guids.Select(s => (FilterRule)ParameterFilterRuleFactory.CreateNotEqualsRule(new ElementId(BuiltInParameter.IFC_GUID), s)).ToList();
        var ef = new ElementParameterFilter(rules);
        var gf = new FilteredElementCollector(document).OfClass(typeof(ParameterFilterElement)).Cast<ParameterFilterElement>().FirstOrDefault(f => f.Name == LINKED_GRID_FILTER);
        if (gf == null) { gf = ParameterFilterElement.Create(document, LINKED_GRID_FILTER, new List<ElementId> { gridCat }, ef); sb.AppendLine("CREATED filter " + LINKED_GRID_FILTER + " (" + guids.Count + " host grids kept)"); }
        else { gf.SetCategories(new List<ElementId> { gridCat }); gf.SetElementFilter(ef); sb.AppendLine("UPDATED filter " + LINKED_GRID_FILTER + " (" + guids.Count + " host grids kept)"); }
        var filtersParam = new ElementId(BuiltInParameter.VIS_GRAPHICS_FILTERS);
        var linkInsts = new FilteredElementCollector(document).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>().ToList();
        foreach (var t in DISC.Select(d => tpl[d]).Concat(new[] { comb }).Distinct())
        {
            if (!t.GetFilters().Contains(gf.Id)) t.AddFilter(gf.Id);
            if (t.GetFilterVisibility(gf.Id)) t.SetFilterVisibility(gf.Id, false);
            if (t.GetNonControlledTemplateParameterIds().Contains(filtersParam))
                sb.AppendLine("WARN template " + t.Name + " doesn't control Filters - its views don't get the filter; add it to the views or let the template control Filters");
            // host filters reach a link only when the link is shown "By host view" (or Custom with host filters)
            var byLink = linkInsts.Where(li => { try { var o = t.GetLinkOverrides(li.Id); return o != null && (o.LinkVisibilityType == LinkVisibility.ByLinkView
                || (o.LinkVisibilityType == LinkVisibility.Custom && o.ViewFilterType == LinkVisibility.ByLinkView)); } catch { return false; } }).ToList();
            if (byLink.Count > 0) sb.AppendLine("WARN template " + t.Name + ": " + byLink.Count + " link(s) use the linked view's settings - the filter doesn't reach them");
        }
        sb.AppendLine("SET linked grids off in " + (DISC.Length + 1) + " templates (filter '" + LINKED_GRID_FILTER + "' unticked)");
    }
}

// ---- views ----
var plans = new FilteredElementCollector(document).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().Where(v => !v.IsTemplate).ToList();
Func<string, Level, View, bool> exists = (name, lvl, t) => plans.Any(p => p.Name == name
    || (t != null && p.GenLevel != null && p.GenLevel.Id == lvl.Id && p.ViewTemplateId == t.Id));
var report = new List<ViewPlan>();
int created = 0, skipped = 0;

// ---- crop extents: the building (drops elevation markers / far annotation) ----
double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
string cropSource = "grids";
if (CROP)
{
    Action<XYZ> grow = p => { minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y); maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y); };
    foreach (Grid g in new FilteredElementCollector(document).OfClass(typeof(Grid))) { grow(g.Curve.GetEndPoint(0)); grow(g.Curve.GetEndPoint(1)); }
    if (minX == double.MaxValue)
    {
        cropSource = "model elements";
        var cats = new List<BuiltInCategory> { BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_MechanicalEquipment,
            BuiltInCategory.OST_PlumbingFixtures, BuiltInCategory.OST_Walls };
        foreach (var e in new FilteredElementCollector(document).WherePasses(new ElementMulticategoryFilter(cats)).WhereElementIsNotElementType())
        { var b = e.get_BoundingBox(null); if (b != null) { grow(b.Min); grow(b.Max); } }
    }
}
bool canCrop = CROP && minX != double.MaxValue;
if (canCrop) { double m = UnitUtils.ConvertToInternalUnits(CROP_MARGIN_MM, UnitTypeId.Millimeters); minX -= m; minY -= m; maxX += m; maxY += m; }

// Setting CropBox makes Revit work through every visible link (3-8 s per view with large links). So: crop one view
// per level with links hidden, copy it for the other views, and only then set names, types and templates.
var linkCat = new ElementId(BuiltInCategory.OST_RvtLinks);
Action<ViewPlan> crop = v =>
{
    bool hide = v.CanCategoryBeHidden(linkCat) && !v.GetCategoryHidden(linkCat);
    if (hide) v.SetCategoryHidden(linkCat, true);
    var cb = v.CropBox; var tr = cb.Transform; var inv = tr.Inverse;
    var pts = new[] { new XYZ(minX, minY, 0), new XYZ(maxX, minY, 0), new XYZ(minX, maxY, 0), new XYZ(maxX, maxY, 0) }.Select(p => inv.OfPoint(p)).ToList();
    v.CropBox = new BoundingBoxXYZ { Transform = tr,
        Min = new XYZ(pts.Min(p => p.X), pts.Min(p => p.Y), cb.Min.Z), Max = new XYZ(pts.Max(p => p.X), pts.Max(p => p.Y), cb.Max.Z) };
    v.CropBoxActive = true; v.CropBoxVisible = false;
    var ac = v.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE);
    if (ac != null && !ac.IsReadOnly) ac.Set(1);
    if (hide) v.SetCategoryHidden(linkCat, false);
};

foreach (var l in levels)
{
    var skippedHere = new List<string>();
    var todo = new List<Tuple<string, ElementId, ElementId>>();   // name, view type, template
    foreach (var k in new[] { "50", "52", "53", "56", "ALL" })
    {
        string name = "SV_" + l.Name + "_" + L[k];
        if (exists(name, l, tpl[k])) { skipped++; skippedHere.Add(L[k]); continue; }
        todo.Add(Tuple.Create(name, vft[k].Id, tpl[k].Id));
    }
    string wn = "WV_" + l.Name + "_" + INITIALS.ToUpper();
    if (plans.Any(p => p.Name == wn)) { skipped++; skippedHere.Add("WV"); }
    else todo.Add(Tuple.Create(wn, workVft.Id, workTpl.Id));
    // a view is skipped when its name exists or the level already has a view with that discipline template
    if (skippedHere.Count > 0) sb.AppendLine("SKIP on " + l.Name + " (already exists): " + string.Join(", ", skippedHere));
    if (todo.Count == 0) continue;

    var first = ViewPlan.Create(document, todo[0].Item2, l.Id);
    first.ViewTemplateId = ElementId.InvalidElementId;
    if (canCrop) crop(first);
    // copy before any template is applied, so no settings leak from one discipline to another
    var made = new List<ViewPlan> { first };
    for (int i = 1; i < todo.Count; i++) made.Add((ViewPlan)document.GetElement(first.Duplicate(ViewDuplicateOption.Duplicate)));
    for (int i = 0; i < todo.Count; i++)
    {
        var v = made[i];
        if (v.GetTypeId() != todo[i].Item2) v.ChangeTypeId(todo[i].Item2);
        v.Name = todo[i].Item1; v.ViewTemplateId = todo[i].Item3; applyScale(v); report.Add(v); created++;
    }
}
if (CROP && report.Count > 0)
    sb.AppendLine(canCrop ? "cropped " + report.Count + " new view(s) to " + cropSource + " + " + CROP_MARGIN_MM + " mm"
        : "WARN no grids or model elements yet - views left uncropped; run crop_views.cs later");
document.Regenerate();

// ---- verify (read back from the model) ----
sb.AppendLine("== CREATED VIEWS: name | level | scale | view type | template | folder / subfolder");
foreach (var v in report)
{
    var a = v.LookupParameter(FOLDER_PARAM); var b = v.LookupParameter(SUBFOLDER_PARAM);
    sb.AppendLine("  " + v.Name + " | " + v.GenLevel.Name + " | 1:" + v.Scale + " | " + document.GetElement(v.GetTypeId()).Name + " | "
        + document.GetElement(v.ViewTemplateId).Name + " | " + (a != null ? a.AsString() : "-") + " / " + (b != null ? b.AsString() : "-"));
}
if (scaleLocked > 0) sb.AppendLine("NOTE " + scaleLocked + " view(s) kept their template's scale (template controls View Scale) - tell the user.");
sb.AppendLine("levels=" + levels.Count + " | created=" + created + " | skipped=" + skipped + " | scale=1:" + SCALE);
return sb.ToString();
