// plumbing-plan-views / crop_views.cs
// MODIFIES THE MODEL. Run in "modify" mode.
// Crops plan views to the building: grid extents + margin (fallback: extents of MEP/wall elements),
// hides the crop frame and turns annotation crop on, so elevation markers and far annotation drop out.
// Views already on a sheet are re-centred in the drawing area, keep their title label position,
// and get a title line as long as the title text.

// ===== INPUTS =====
string[] VIEW_NAMES = { };       // exact view names to crop; empty = every SV_/WV_ plan view without an active crop
double CROP_MARGIN_MM = 2000;    // model distance kept around the grid / element extents
double RIGHT_COLUMN_MM = 205;    // sheet layout (same as sheets-from-list): width kept free at the right
double MARGIN_MM = 10;           // margin around the drawing area
double LABEL_SPACE_MM = 20;      // room kept under the view for its title label
// ==================

Func<double, double> ft = v => UnitUtils.ConvertToInternalUnits(v, UnitTypeId.Millimeters);
Func<double, double> mm = v => Math.Round(UnitUtils.ConvertFromInternalUnits(v, UnitTypeId.Millimeters));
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
var viewIds = new HashSet<long>(views.Select(v => v.Id.Value));
var onSheet = new FilteredElementCollector(document).OfClass(typeof(Viewport)).Cast<Viewport>().Where(x => viewIds.Contains(x.ViewId.Value)).ToList();
var labelOffsets = onSheet.ToDictionary(x => x.Id.Value, x => x.LabelOffset);   // keep label position relative to the box

foreach (var v in views)
{
    var cb = v.CropBox; var tr = cb.Transform; var inv = tr.Inverse;
    var pts = new[] { new XYZ(minX, minY, 0), new XYZ(maxX, minY, 0), new XYZ(minX, maxY, 0), new XYZ(maxX, maxY, 0) }.Select(p => inv.OfPoint(p)).ToList();
    v.CropBox = new BoundingBoxXYZ { Transform = tr,
        Min = new XYZ(pts.Min(p => p.X), pts.Min(p => p.Y), cb.Min.Z), Max = new XYZ(pts.Max(p => p.X), pts.Max(p => p.Y), cb.Max.Z) };
    v.CropBoxActive = true;
    v.CropBoxVisible = false;
    var ac = v.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE);
    if (ac != null && !ac.IsReadOnly) ac.Set(1);
}
document.Regenerate();
sb.AppendLine("cropped " + views.Count + " view(s) to " + source + " + " + CROP_MARGIN_MM + " mm");

foreach (var vp in onSheet)
{
    var sheet = document.GetElement(vp.SheetId) as ViewSheet;
    var tb = new FilteredElementCollector(document, sheet.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).FirstElement();
    if (tb != null)
    {
        var bb = tb.get_BoundingBox(sheet);
        double x0 = bb.Min.X + ft(MARGIN_MM), x1 = bb.Max.X - ft(RIGHT_COLUMN_MM), y0 = bb.Min.Y + ft(MARGIN_MM), y1 = bb.Max.Y - ft(MARGIN_MM);
        vp.SetBoxCenter(new XYZ((x0 + x1) / 2, (y0 + y1) / 2 + ft(LABEL_SPACE_MM) / 2, 0));
    }
    vp.LabelOffset = labelOffsets[vp.Id.Value];
    vp.LabelLineLength = ft(1);
    document.Regenerate();
    var lab = vp.GetLabelOutline();
    vp.LabelLineLength = lab.MaximumPoint.X - lab.MinimumPoint.X;
    var o = vp.GetBoxOutline();
    sb.AppendLine("  " + sheet.SheetNumber + " | " + document.GetElement(vp.ViewId).Name + " now "
        + mm(o.MaximumPoint.X - o.MinimumPoint.X) + "x" + mm(o.MaximumPoint.Y - o.MinimumPoint.Y) + " mm, re-centred, title line fitted");
}
return sb.ToString();
