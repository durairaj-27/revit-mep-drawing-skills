// plumbing-plan-views / crop_views.cs
// MODIFIES THE MODEL. Run in "modify" mode (dry run first).
// Crops plan views to the building: grid extents + margin (fallback: extents of MEP/wall elements),
// hides the crop frame and turns annotation crop on, so elevation markers and far annotation drop out.

// ===== INPUTS =====
string[] VIEW_NAMES = { };       // exact view names to crop; empty = every SV_/WV_ plan view without an active crop
double CROP_MARGIN_MM = 2000;    // model distance kept around the grid / element extents
// ==================

Func<double, double> ft = v => UnitUtils.ConvertToInternalUnits(v, UnitTypeId.Millimeters);
var sb = new System.Text.StringBuilder();
double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
Action<XYZ> grow = p => { minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y); maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y); };

string source = "grids";
foreach (Grid g in new FilteredElementCollector(document).OfClass(typeof(Grid)))
{ grow(g.Curve.GetEndPoint(0)); grow(g.Curve.GetEndPoint(1)); }
if (minX == double.MaxValue)
{
    source = "model elements";
    var cats = new List<BuiltInCategory> { BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_MechanicalEquipment,
        BuiltInCategory.OST_PlumbingFixtures, BuiltInCategory.OST_Walls };
    foreach (var e in new FilteredElementCollector(document).WherePasses(new ElementMulticategoryFilter(cats)).WhereElementIsNotElementType())
    { var b = e.get_BoundingBox(null); if (b != null) { grow(b.Min); grow(b.Max); } }
}
if (minX == double.MaxValue) return "STOP: no grids or model elements to crop to. Ask the user to crop the views by hand.";
double m = ft(CROP_MARGIN_MM);
minX -= m; minY -= m; maxX += m; maxY += m;

var views = new FilteredElementCollector(document).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().Where(v => !v.IsTemplate
    && (VIEW_NAMES.Length > 0 ? VIEW_NAMES.Contains(v.Name) : ((v.Name.StartsWith("SV_") || v.Name.StartsWith("WV_")) && !v.CropBoxActive))).ToList();
int done = 0;
foreach (var v in views)
{
    var cb = v.CropBox; var tr = cb.Transform; var inv = tr.Inverse;
    var pts = new[] { new XYZ(minX, minY, 0), new XYZ(maxX, minY, 0), new XYZ(minX, maxY, 0), new XYZ(maxX, maxY, 0) }.Select(p => inv.OfPoint(p)).ToList();
    var nb = new BoundingBoxXYZ { Transform = tr,
        Min = new XYZ(pts.Min(p => p.X), pts.Min(p => p.Y), cb.Min.Z), Max = new XYZ(pts.Max(p => p.X), pts.Max(p => p.Y), cb.Max.Z) };
    v.CropBox = nb;
    v.CropBoxActive = true;
    v.CropBoxVisible = false;
    var ac = v.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE);
    if (ac != null && !ac.IsReadOnly) ac.Set(1);
    done++;
}
document.Regenerate();
sb.AppendLine("cropped " + done + " view(s) to " + source + " + " + CROP_MARGIN_MM + " mm");
// report sheet size of each cropped view that is on a sheet
foreach (var vp in new FilteredElementCollector(document).OfClass(typeof(Viewport)).Cast<Viewport>().Where(x => views.Any(v => v.Id == x.ViewId)))
{
    var o = vp.GetBoxOutline();
    sb.AppendLine("  on sheet: " + document.GetElement(vp.ViewId).Name + " now "
        + Math.Round(UnitUtils.ConvertFromInternalUnits(o.MaximumPoint.X - o.MinimumPoint.X, UnitTypeId.Millimeters)) + "x"
        + Math.Round(UnitUtils.ConvertFromInternalUnits(o.MaximumPoint.Y - o.MinimumPoint.Y, UnitTypeId.Millimeters)) + " mm");
}
return sb.ToString();
