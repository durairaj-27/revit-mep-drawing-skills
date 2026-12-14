// align_tag_columns.cs - line up riser and fixture tags in tidy columns, like a hand-drawn plan.
// Run AFTER tag_risers_fixtures.cs, with send_code_to_revit, mode modify. Only MOVES existing tags (no delete);
// more than 50 moved tags need a dry run + plan first.
// Tags whose elements stand close together (one bathroom, one shaft) form a cluster. Each cluster gets
// up to two columns: elements on the left half -> column left of the cluster (text right-aligned),
// right half -> column right of it (text left-aligned). Rows are evenly spaced and follow the elements
// top-down, so leaders fan out without crossing: sloped leader from the element to an elbow, then a
// short level shoulder into the text. Tags on horizontal pipes are left alone.
// ===== INPUTS =====
string VIEW_NAME = "";        // plan view ("" = active view)
double CLUSTER_MM = 1000;     // model mm: elements closer than this (chained) share columns
double ELBOW_MM = 4;          // paper mm: elbow distance out from the outermost element of the cluster
double SHOULDER_MM = 3;       // paper mm: level shoulder from elbow to text
double ROW_MM = 4.2;          // paper mm: row pitch (text height + gap)
double TEXT_SCALE = 1.0; double TEXT_H_MM = 3.4; double GAP_MM = 1.0; double ATTACH_DY_MM = 0.51;
double RISER_MIN_MM = 100;    // a pipe is a riser if it is mostly vertical and at least this long
// ==================
double ft = 304.8;
var view = string.IsNullOrEmpty(VIEW_NAME) ? document.ActiveView as ViewPlan
  : new FilteredElementCollector(document).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().FirstOrDefault(x => !x.IsTemplate && x.Name == VIEW_NAME);
if (view == null) return "STOP: plan view '" + VIEW_NAME + "' not found";
double k = view.Scale / ft; XYZ R = view.RightDirection, U = view.UpDirection;
Func<XYZ, double> pu = q => q.DotProduct(R); Func<XYZ, double> pv = q => q.DotProduct(U);
Func<double, double, XYZ, XYZ> at = (u, v, refp) => refp + R * (u - pu(refp)) + U * (v - pv(refp));
Func<string, double> halfW = s => { double w = 0;
  foreach (var ch in s ?? "") w += ch == 'W' || ch == 'M' ? 3.0 : char.IsUpper(ch) ? 2.0 : char.IsDigit(ch) ? 1.7 : ch == 'ø' || ch == 'Ø' ? 1.8 : ch == '-' || ch == '.' || ch == ' ' ? 1.0 : 1.6;
  return Math.Max(2.0, w) * TEXT_SCALE * k / 2; };

// ---- tags to arrange: one element each, a plumbing fixture / equipment / accessory or a riser ----
var items = new List<Tuple<IndependentTag, Element, XYZ>>(); // tag, element, anchor (where its leader starts)
var movable = new HashSet<long>();
foreach (var t in new FilteredElementCollector(document, view.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>()) {
  var ids = t.GetTaggedLocalElementIds(); if (ids.Count != 1 || !t.HasLeader) continue;
  var e = document.GetElement(ids.First()); if (e == null) continue; XYZ anc = null;
  if (e is Autodesk.Revit.DB.Plumbing.Pipe p) {
    var c = (p.Location as LocationCurve)?.Curve; if (c == null) continue; var d = c.GetEndPoint(1) - c.GetEndPoint(0);
    if (Math.Abs(d.Z) > 0.9 * c.Length && c.Length * ft >= RISER_MIN_MM) anc = c.Evaluate(0.5, true);
  } else if (e is FamilyInstance) {
    var bb = e.get_BoundingBox(view); if (bb != null) anc = (bb.Min + bb.Max) / 2;
  }
  if (anc == null) continue;
  items.Add(Tuple.Create(t, e, anc)); movable.Add(t.Id.Value);
}
if (items.Count == 0) return "nothing to arrange in " + view.Name;

// ---- obstacles: everything except the tags being moved ----
var boxes = new List<double[]>(); var segs = new List<double[]>();
Action<BoundingBoxXYZ> addBB = bb => { if (bb == null) return;
  boxes.Add(new[] { Math.Min(pu(bb.Min), pu(bb.Max)), Math.Min(pv(bb.Min), pv(bb.Max)), Math.Max(pu(bb.Min), pu(bb.Max)), Math.Max(pv(bb.Min), pv(bb.Max)) }); };
var annFilter = new LogicalOrFilter(new List<ElementFilter> { new ElementClassFilter(typeof(IndependentTag)), new ElementClassFilter(typeof(SpatialElementTag)), new ElementClassFilter(typeof(TextNote)) });
foreach (var e in new FilteredElementCollector(document, view.Id).WherePasses(annFilter).ToElements()) {
  if (movable.Contains(e.Id.Value)) continue;
  if (e is IndependentTag it) { var h = it.TagHeadPosition; double ew = halfW(it.TagText), eh = TEXT_H_MM * k / 2; boxes.Add(new[] { pu(h) - ew, pv(h) - eh, pu(h) + ew, pv(h) + eh }); }
  else addBB(e.get_BoundingBox(view));
}
foreach (var bic in new[] { BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_PlumbingFixtures, BuiltInCategory.OST_PipeAccessory })
  foreach (var e in new FilteredElementCollector(document, view.Id).OfCategory(bic).WhereElementIsNotElementType().ToElements()) addBB(e.get_BoundingBox(view));
foreach (Grid gr in new FilteredElementCollector(document, view.Id).OfClass(typeof(Grid)).Cast<Grid>()) {
  try { foreach (var gc in gr.GetCurvesInView(DatumExtentType.ViewSpecific, view))
    foreach (var ep in new[] { gc.GetEndPoint(0), gc.GetEndPoint(1) }) {
      var ctr = ep + (ep - gc.Evaluate(0.5, true)).Normalize() * 5 * k; double rr = 5.5 * k;
      boxes.Add(new[] { pu(ctr) - rr, pv(ctr) - rr, pu(ctr) + rr, pv(ctr) + rr }); } } catch { }
}
foreach (var p in new FilteredElementCollector(document, view.Id).OfClass(typeof(Autodesk.Revit.DB.Plumbing.Pipe)).Cast<Autodesk.Revit.DB.Plumbing.Pipe>()) {
  var c = (p.Location as LocationCurve)?.Curve; if (c == null) continue; var a = c.GetEndPoint(0); var b = c.GetEndPoint(1);
  if (Math.Abs((b - a).Z) < 0.9 * c.Length) segs.Add(new[] { pu(a), pv(a), pu(b), pv(b) });
}
Func<double[], double[], bool> boxHit = (a, b) => a[0] < b[2] && b[0] < a[2] && a[1] < b[3] && b[1] < a[3];
Func<double[], double[], bool> segHit = (r, s) => {
  double x0 = s[0], y0 = s[1], dx = s[2] - s[0], dy = s[3] - s[1], q0 = 0, q1 = 1;
  double[] pp = { -dx, dx, -dy, dy }; double[] qq = { x0 - r[0], r[2] - x0, y0 - r[1], r[3] - y0 };
  for (int i = 0; i < 4; i++) {
    if (Math.Abs(pp[i]) < 1e-12) { if (qq[i] < 0) return false; }
    else { double tt = qq[i] / pp[i]; if (pp[i] < 0) { if (tt > q1) return false; if (tt > q0) q0 = tt; } else { if (tt < q0) return false; if (tt < q1) q1 = tt; } }
  }
  return true; };
Func<double[], double[], bool> cross = (p, q) => {
  Func<double, double, double, double, double, double, double> o = (ax, ay, bx, by, cx, cy) => (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
  double d1 = o(p[0], p[1], p[2], p[3], q[0], q[1]), d2 = o(p[0], p[1], p[2], p[3], q[2], q[3]);
  double d3 = o(q[0], q[1], q[2], q[3], p[0], p[1]), d4 = o(q[0], q[1], q[2], q[3], p[2], p[3]);
  return d1 * d2 < 0 && d3 * d4 < 0; };

// ---- clusters (chained by plan distance) ----
int N = items.Count; var par = Enumerable.Range(0, N).ToArray();
Func<int, int> root = x => { while (par[x] != x) x = par[x] = par[par[x]]; return x; };
for (int i = 0; i < N; i++) for (int j = i + 1; j < N; j++) {
  var a = items[i].Item3; var b = items[j].Item3;
  if (Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) * ft < CLUSTER_MM) par[root(i)] = root(j);
}
var clusters = Enumerable.Range(0, N).GroupBy(root).Select(gp => gp.ToList()).OrderByDescending(c => c.Count).ToList();

double g = GAP_MM * k, hh = TEXT_H_MM * k / 2, step = ROW_MM * k;
int nMoved = 0, nCols = 0, nClash = 0; var notes = new List<string>();
foreach (var cl in clusters) {
  var us = cl.ToDictionary(i => i, i => pu(items[i].Item3)); var vs = cl.ToDictionary(i => i, i => pv(items[i].Item3));
  double uMin = us.Values.Min(), uMax = us.Values.Max(), uMid = (uMin + uMax) / 2;
  // split left/right at the widest gap in u if it is clear, else at the middle
  var sortedU = cl.OrderBy(i => us[i]).ToList(); double cut = uMid; double bestGap = 0;
  for (int i = 1; i < sortedU.Count; i++) { double gap = us[sortedU[i]] - us[sortedU[i - 1]]; if (gap > bestGap) { bestGap = gap; cut = (us[sortedU[i]] + us[sortedU[i - 1]]) / 2; } }
  if (bestGap < 2 * k) cut = uMid;
  var sides = new List<Tuple<int, List<int>>>();
  var left = cl.Where(i => us[i] < cut).ToList(); var right = cl.Where(i => us[i] >= cut).ToList();
  if (cl.Count == 1 || left.Count == 0 || right.Count == 0) { // all on one side: the side with fewer clashes is picked below
    sides.Add(Tuple.Create(0, cl)); } else { sides.Add(Tuple.Create(-1, left)); sides.Add(Tuple.Create(1, right)); }
  foreach (var sd in sides) {
    var col = sd.Item2; int n = col.Count;
    // rows top-down by the elements' height in the plan; ties: the element nearer the column first
    double best = double.MaxValue; double[] bRect = null; List<double[]> bLead = null; int[] bOrd = null; double bEdge = 0, bElb = 0; int bS = 0; double bTop = 0;
    foreach (int s in sd.Item1 == 0 ? new[] { 1, -1 } : new[] { sd.Item1 })
    foreach (var el in new[] { ELBOW_MM, ELBOW_MM + 3, ELBOW_MM + 6 })
    foreach (var shift in new[] { 0.0, 0.5, -0.5, 1, -1, 1.5, -1.5, 2, -2 }) {
      double outer = s > 0 ? cl.Max(i => us[i]) : cl.Min(i => us[i]);
      double elb = outer + s * el * k, edge = elb + s * SHOULDER_MM * k; // edge: text side nearest the elements
      var ord = col.OrderByDescending(i => Math.Round(vs[i] / (0.2 * k))).ThenBy(i => s * us[i] * -1).ToList();
      double top = col.Average(i => vs[i]) + (n - 1) / 2.0 * step + shift * step;
      // swap neighbours whose leaders cross
      for (int pass = 0; pass < n; pass++) for (int r = 0; r + 1 < n; r++) {
        var a = ord[r]; var b = ord[r + 1];
        var la = new[] { us[a], vs[a], elb, top - r * step }; var lb = new[] { us[b], vs[b], elb, top - (r + 1) * step };
        if (cross(la, lb)) { ord[r] = b; ord[r + 1] = a; }
      }
      double maxHw = col.Max(i => halfW(items[i].Item1.TagText));
      var lead = new List<double[]>(); double cost = 0;
      for (int r = 0; r < n; r++) { int i = ord[r]; double row = top - r * step;
        lead.Add(new[] { us[i], vs[i], elb, row }); lead.Add(new[] { elb, row, edge, row });
        cost += Math.Abs(row - vs[i]) / step * 0.05; } // prefer rows level with their elements
      var rect = new[] { Math.Min(edge, edge + s * 2 * maxHw) - g, top - (n - 1) * step - hh - g, Math.Max(edge, edge + s * 2 * maxHw) + g, top + hh + g };
      for (int a = 0; a < lead.Count; a++) for (int b = a + 1; b < lead.Count; b++) if (cross(lead[a], lead[b])) cost += 10;
      cost += boxes.Count(b => boxHit(rect, b)) * 10 + segs.Count(q => segHit(rect, q)) * 3 + lead.Sum(L => segs.Count(q => cross(L, q))) * 1;
      if (cost < best) { best = cost; bRect = rect; bLead = lead; bOrd = ord.ToArray(); bEdge = edge; bElb = elb; bS = s; bTop = top; }
    }
    if (best >= 10) { nClash++; notes.Add(string.Join("/", col.Select(i => items[i].Item1.TagText)) + " (tag " + items[col[0]].Item1.Id.Value + ")"); }
    for (int r = 0; r < n; r++) {
      int i = bOrd[r]; var t = items[i].Item1; var anc = items[i].Item3; double row = bTop - r * step; double hw = halfW(t.TagText);
      t.LeaderEndCondition = LeaderEndCondition.Attached;
      t.TagHeadPosition = at(bEdge + bS * hw, row, anc) - U * (ATTACH_DY_MM * k);
      try { t.SetLeaderElbow(t.GetTaggedReferences().First(), at(bElb, row, anc)); } catch { }
      nMoved++;
    }
    boxes.Add(bRect); segs.AddRange(bLead); nCols++;
  }
}
var sb = new System.Text.StringBuilder();
sb.AppendLine("View: " + view.Name + " 1:" + view.Scale);
sb.AppendLine("tags moved: " + nMoved + " | clusters: " + clusters.Count + " (sizes " + string.Join(",", clusters.Select(c => c.Count)) + ") | columns: " + nCols + " | columns with a clash: " + nClash);
foreach (var s in notes.Take(20)) sb.AppendLine("  check by eye: " + s);
return sb.ToString();
