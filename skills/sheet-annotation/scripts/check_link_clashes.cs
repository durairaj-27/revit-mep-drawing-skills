// check_link_clashes.cs - after architecture/structure models are linked (or reloaded with changes): find the tags in
// one plan view whose text now sits on a linked wall, column, door, window or stair.
// Run with send_code_to_revit. DELETE_PIPE_TAGS = false: mode query, only a list. DELETE_PIPE_TAGS = true: mode modify -
// deletes the clashing tags on horizontal pipes together with the other rows of their stack, so tag_pipes.cs can
// tag those size zones again (it skips zones that still have a tag, so the good tags stay as they are).
// Riser, fixture and equipment tags are not deleted: align_tag_columns.cs moves them clear of the links.
// ===== INPUTS =====
string VIEW_NAME = "";        // plan view ("" = active view)
bool DELETE_PIPE_TAGS = false; // true = delete clashing pipe tags (+ their stack) for re-tagging
double TEXT_SCALE = 1.0; double TEXT_H_MM = 3.4; double ATTACH_DY_MM = 0.51;
double ATTACH_DY_FIXTURE_MM = 0; // fixture and equipment tags: Revit attaches their leader level with the tag head (0.51 is for the pipe tag)
double RISER_MIN_MM = 100;    // a pipe is a riser if it is mostly vertical and at least this long
bool AVOID_LINKS = true;
BuiltInCategory[] LINK_CATEGORIES = { BuiltInCategory.OST_Walls, BuiltInCategory.OST_Columns, BuiltInCategory.OST_StructuralColumns,
  BuiltInCategory.OST_Doors, BuiltInCategory.OST_Windows, BuiltInCategory.OST_Stairs }; // linked categories that are obstacles
// ==================
double ft = 304.8;
var view = string.IsNullOrEmpty(VIEW_NAME) ? document.ActiveView as ViewPlan
  : new FilteredElementCollector(document).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().FirstOrDefault(x => !x.IsTemplate && x.Name == VIEW_NAME);
if (view == null) return "STOP: plan view '" + VIEW_NAME + "' not found";
double k = view.Scale / ft; XYZ R = view.RightDirection, U = view.UpDirection;
Func<XYZ, double> pu = q => q.DotProduct(R); Func<XYZ, double> pv = q => q.DotProduct(U);
Func<string, double> halfW = s => { double w = 0;
  foreach (var ch in s ?? "") w += ch == 'W' || ch == 'M' ? 3.0 : char.IsUpper(ch) ? 2.0 : char.IsDigit(ch) ? 1.7 : ch == 'ø' || ch == 'Ø' ? 1.8 : ch == '-' || ch == '.' || ch == ' ' ? 1.0 : 1.6;
  return Math.Max(2.0, w) * TEXT_SCALE * k / 2; };
Func<double[], double[], bool> boxHit = (a, b) => a[0] < b[2] && b[0] < a[2] && a[1] < b[3] && b[1] < a[3];
Func<double[], double[], bool> segHit = (r, s) => { // Liang-Barsky: does segment s cross rectangle r
  double x0 = s[0], y0 = s[1], dx = s[2] - s[0], dy = s[3] - s[1], q0 = 0, q1 = 1;
  double[] pp = { -dx, dx, -dy, dy }; double[] qq = { x0 - r[0], r[2] - x0, y0 - r[1], r[3] - y0 };
  for (int i = 0; i < 4; i++) {
    if (Math.Abs(pp[i]) < 1e-12) { if (qq[i] < 0) return false; }
    else { double tt = qq[i] / pp[i]; if (pp[i] < 0) { if (tt > q1) return false; if (tt > q0) q0 = tt; } else { if (tt < q0) return false; if (tt < q1) q1 = tt; } }
  }
  return true; };
// ---- linked models (architecture, structure) seen in this view: text must not sit on their walls, columns, doors ----
// Walls become two face lines, other elements boxes; only what the view's cut plane cuts and the crop shows.
// Kept in a grid of 2 m cells so big models stay fast. (Same block in tag_pipes, tag_risers_fixtures, align_tag_columns, check_link_clashes.)
var linkNames = new List<string>(); int nLinkWalls = 0, nLinkOther = 0;
double lcell = 2000 / ft; var lgrid = new Dictionary<long, List<double[]>>(); // seg = 4 numbers, box = 5 (last unused)
Func<double, long> lci = x => (long)Math.Floor(x / lcell);
Action<double[], double[]> lput = (item, r) => { for (long x = lci(r[0]); x <= lci(r[2]); x++) for (long y = lci(r[1]); y <= lci(r[3]); y++) {
  long key = x * 1000003 + y; if (!lgrid.TryGetValue(key, out var L)) lgrid[key] = L = new List<double[]>(); L.Add(item); } };
Func<double[], int> linkHits = r => { var hit = new HashSet<double[]>();  // how many linked walls/elements the rectangle touches
  for (long x = lci(r[0]); x <= lci(r[2]); x++) for (long y = lci(r[1]); y <= lci(r[3]); y++)
    if (lgrid.TryGetValue(x * 1000003 + y, out var L)) foreach (var it in L) if (!hit.Contains(it) && (it.Length == 4 ? segHit(r, it) : boxHit(r, it))) hit.Add(it);
  return hit.Count; };
if (AVOID_LINKS) {
  double cutZ = double.NaN;
  try { var vr = view.GetViewRange(); var cl = document.GetElement(vr.GetLevelId(PlanViewPlane.CutPlane)) as Level ?? view.GenLevel;
        cutZ = cl.ProjectElevation + vr.GetOffset(PlanViewPlane.CutPlane); } catch { }
  double[] crop = null;
  if (view.CropBoxActive) { var cb = view.CropBox; var ct = cb.Transform;
    var cc = new[] { cb.Min, cb.Max, new XYZ(cb.Min.X, cb.Max.Y, cb.Min.Z), new XYZ(cb.Max.X, cb.Min.Y, cb.Min.Z) }.Select(q => ct.OfPoint(q)).ToList();
    crop = new[] { cc.Min(pu), cc.Min(pv), cc.Max(pu), cc.Max(pv) }; }
  var lfilter = new ElementMulticategoryFilter(LINK_CATEGORIES.ToList());
  foreach (var li in new FilteredElementCollector(document, view.Id).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()) {
    var ld = li.GetLinkDocument(); if (ld == null) continue; var T = li.GetTotalTransform(); linkNames.Add(ld.Title);
    foreach (var e in new FilteredElementCollector(ld).WherePasses(lfilter).WhereElementIsNotElementType()) {
      var bb = e.get_BoundingBox(null); if (bb == null) continue;
      var cs = new[] { bb.Min, bb.Max, new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z), new XYZ(bb.Max.X, bb.Min.Y, bb.Max.Z) }.Select(q => T.OfPoint(q)).ToList();
      if (!double.IsNaN(cutZ) && (cs.Min(q => q.Z) > cutZ || cs.Max(q => q.Z) < cutZ)) continue; // not cut by this plan
      var r = new[] { cs.Min(pu), cs.Min(pv), cs.Max(pu), cs.Max(pv) };
      if (crop != null && !boxHit(r, crop)) continue;
      if (e is Wall w && (w.Location as LocationCurve)?.Curve is Curve wc) {
        double hw = w.Width / 2; int key = 0; try { key = w.get_Parameter(BuiltInParameter.WALL_KEY_REF_PARAM).AsInteger(); } catch { }
        XYZ ori = T.OfVector(w.Orientation); double off = key == 2 ? -hw : key == 3 ? hw : 0; // location line on a finish face: shift to the centre
        var pts = wc.Tessellate().Select(q => T.OfPoint(q) + ori * off).ToList();
        for (int i = 0; i + 1 < pts.Count; i++) {
          var d = pts[i + 1] - pts[i]; var nn = new XYZ(-d.Y, d.X, 0); if (nn.GetLength() < 1e-9) continue; nn = nn.Normalize() * hw;
          foreach (var o in new[] { nn, nn.Negate() }) {
            var sg = new[] { pu(pts[i] + o), pv(pts[i] + o), pu(pts[i + 1] + o), pv(pts[i + 1] + o) };
            lput(sg, new[] { Math.Min(sg[0], sg[2]), Math.Min(sg[1], sg[3]), Math.Max(sg[0], sg[2]), Math.Max(sg[1], sg[3]) }); } }
        nLinkWalls++;
      } else { lput(new[] { r[0], r[1], r[2], r[3], 0 }, r); nLinkOther++; }
    }
  }
}
string linkReport = linkNames.Count == 0 ? "linked models: none visible" : "linked models: " + string.Join(", ", linkNames.Distinct()) + " (" + nLinkWalls + " walls, " + nLinkOther + " other elements as obstacles)";
if (linkNames.Count == 0) return "View: " + view.Name + "\n" + linkReport + " - nothing to check (load the links and make them visible in the view)";

// ---- every tag's text box, and what it tags ----
var tags = new List<Tuple<IndependentTag, double[], string>>(); // tag, text box, kind: pipe / riser-fixture-equipment / other
foreach (var t in new FilteredElementCollector(document, view.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>()) {
  var h = t.TagHeadPosition + U * ((t.Category.Id.Value == (long)BuiltInCategory.OST_PipeTags ? ATTACH_DY_MM : ATTACH_DY_FIXTURE_MM) * k); double ew = halfW(t.TagText), eh = TEXT_H_MM * k / 2;
  var box = new[] { pu(h) - ew, pv(h) - eh, pu(h) + ew, pv(h) + eh };
  var ids = t.GetTaggedLocalElementIds(); var el = ids.Count == 1 ? document.GetElement(ids.First()) : null; string kind = "other";
  if (el is Autodesk.Revit.DB.Plumbing.Pipe p && (p.Location as LocationCurve)?.Curve is Curve c) {
    var d = c.GetEndPoint(1) - c.GetEndPoint(0); kind = Math.Abs(d.Z) > 0.9 * c.Length && c.Length * ft >= RISER_MIN_MM ? "column" : "pipe";
  } else if (el is FamilyInstance) kind = "column";
  tags.Add(Tuple.Create(t, box, kind));
}
var clash = tags.Where(x => linkHits(x.Item2) > 0).ToList();

// ---- pipe tags to delete: the clashing ones plus the other rows of their stack (pipe tags right above/below, overlapping) ----
var del = new HashSet<long>();
if (DELETE_PIPE_TAGS) {
  var pipeTags = tags.Where(x => x.Item3 == "pipe").ToList(); double step = (TEXT_H_MM + 1.0) * k;
  var todo = new Queue<Tuple<IndependentTag, double[], string>>(clash.Where(x => x.Item3 == "pipe"));
  foreach (var x in todo) del.Add(x.Item1.Id.Value);
  while (todo.Count > 0) { var a = todo.Dequeue();
    foreach (var b in pipeTags) { if (del.Contains(b.Item1.Id.Value)) continue;
      bool overlapU = a.Item2[0] < b.Item2[2] && b.Item2[0] < a.Item2[2]; double dv = Math.Abs((a.Item2[1] + a.Item2[3]) / 2 - (b.Item2[1] + b.Item2[3]) / 2);
      if (overlapU && dv < step * 1.2) { del.Add(b.Item1.Id.Value); todo.Enqueue(b); } } }
  if (del.Count > 0) document.Delete(del.Select(i => new ElementId(i)).ToList());
}

var sb = new System.Text.StringBuilder();
sb.AppendLine("View: " + view.Name + " 1:" + view.Scale);
sb.AppendLine(linkReport);
sb.AppendLine("tags: " + tags.Count + " | text on a linked element: " + clash.Count
  + " (pipe tags " + clash.Count(x => x.Item3 == "pipe") + ", riser/fixture/equipment tags " + clash.Count(x => x.Item3 == "column") + ", other " + clash.Count(x => x.Item3 == "other") + ")");
if (DELETE_PIPE_TAGS) sb.AppendLine("pipe tags deleted for re-tagging (with their stacks): " + del.Count);
foreach (var x in clash.Take(40)) sb.AppendLine("  " + x.Item3 + ": " + x.Item1.TagText + " (tag " + x.Item1.Id.Value + ")");
sb.AppendLine("next: " + (clash.Any(x => x.Item3 == "pipe") ? (DELETE_PIPE_TAGS ? "run tag_pipes.cs, " : "run again with DELETE_PIPE_TAGS = true, then tag_pipes.cs, ") : "")
  + (clash.Any(x => x.Item3 == "column") ? "run align_tag_columns.cs, " : "") + "then check_tags_image.cs");
return sb.ToString();
