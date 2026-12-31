// tag_risers_fixtures.cs - tag risers (vertical pipes) and plumbing fixtures in one plan view.
// Run with send_code_to_revit, mode modify. More than 50 new tags need a dry run + plan first.
// Risers: one tag per riser position and system; risers of different systems that stand close
//   together share one stack (supply above return unless the leaders would cross): leader from the riser to an
//   elbow, then a level shoulder into the text.
// Fixtures: one tag per fixture with a straight leader, text to the side; the nearest free spot wins
//   (right side and slightly up first, like a hand-drawn plan).
// Mechanical equipment (radiators, meters): text centred above the element (below if above is taken),
//   short straight leader; equipment taller than wide gets the text beside it.
// No free spot: the tag goes where it clashes least and is listed as "check by eye".
// Already tagged elements are skipped, so the script is safe to run again.
// ===== INPUTS =====
string VIEW_NAME = "";                                    // plan view ("" = active view)
string RISER_TAG = "CW_TAG_Pipe_SystemAbbreviation";      // pipe tag family (or type) for risers; "" = skip risers
string FIXTURE_TAG = "CW_TAG_PlumbingFixture_DrwTypeMark";// fixture tag family (or type); "" = skip fixtures
string FIXTURE_FAMILY_CONTAINS = "Domestic-Water";        // tag only fixtures whose family name contains this ("" = all)
string FIXTURE_TEXT_PARAM = "DrwTypeMark_Type_CW";        // type parameter the fixture tag shows (for the text width); "" = read the tag (slow)
string EQUIPMENT_TAG = "CW_TAG_MechanicalEquipment_DrwTypeMarkID"; // mechanical equipment tag family (or type); "" = skip equipment
double EQUIP_GAP_MM = 3;      // paper mm between the equipment and the text (the leader length)
double EQUIP_DX_MM = -0.19;   // paper mm: tag head left of the leader point so the leader hangs straight (depends on the tag family: measure on one tag placed by hand)
double RISER_MIN_MM = 100;    // shorter vertical pipes are ignored
double SAME_RISER_MM = 30;    // vertical pipes of one system closer than this are one riser
double STACK_MM = 300;        // risers of different systems closer than this share one stack
double ELBOW_MM = 4;          // riser leader: elbow distance out from the outermost riser (paper mm)
double SHOULDER_MM = 3;       // level shoulder from elbow to text (paper mm)
double TEXT_SCALE = 1.0;      // text width factor (1.0 = 2.5 mm text in Arial-like fonts)
double TEXT_H_MM = 3.4; double GAP_MM = 1.0; double ATTACH_DY_MM = 0.51;
double ATTACH_DY_FIXTURE_MM = 0; // fixture and equipment tags: Revit attaches their leader level with the tag head (0.51 is for the pipe tag)
bool AVOID_PIPES = true; int MAX_TAGS = 200; double TIME_LIMIT_S = 35;
bool AVOID_LINKS = true;   // keep tag text off linked walls, columns, doors, windows, stairs (architecture/structure links)
BuiltInCategory[] LINK_CATEGORIES = { BuiltInCategory.OST_Walls, BuiltInCategory.OST_Columns, BuiltInCategory.OST_StructuralColumns,
  BuiltInCategory.OST_Doors, BuiltInCategory.OST_Windows, BuiltInCategory.OST_Stairs }; // linked categories that are obstacles
// ==================
var t0 = DateTime.Now; Func<double> secs = () => (DateTime.Now - t0).TotalSeconds;
double ft = 304.8;
var view = string.IsNullOrEmpty(VIEW_NAME) ? document.ActiveView as ViewPlan
  : new FilteredElementCollector(document).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().FirstOrDefault(x => !x.IsTemplate && x.Name == VIEW_NAME);
if (view == null) return "STOP: plan view '" + VIEW_NAME + "' not found";
double k = view.Scale / ft; XYZ R = view.RightDirection, U = view.UpDirection;
Func<BuiltInCategory, string, FamilySymbol> findTag = (bic, name) => string.IsNullOrEmpty(name) ? null :
  new FilteredElementCollector(document).OfCategory(bic).WhereElementIsElementType().OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
    .OrderBy(s => s.FamilyName == name ? 0 : 1).FirstOrDefault(s => s.FamilyName == name || s.Name == name);
var riserTag = findTag(BuiltInCategory.OST_PipeTags, RISER_TAG);
var fixTag = findTag(BuiltInCategory.OST_PlumbingFixtureTags, FIXTURE_TAG);
if (!string.IsNullOrEmpty(RISER_TAG) && riserTag == null) return "STOP: pipe tag '" + RISER_TAG + "' not loaded";
if (!string.IsNullOrEmpty(FIXTURE_TAG) && fixTag == null) return "STOP: fixture tag '" + FIXTURE_TAG + "' not loaded";
var eqTag = findTag(BuiltInCategory.OST_MechanicalEquipmentTags, EQUIPMENT_TAG);
if (!string.IsNullOrEmpty(EQUIPMENT_TAG) && eqTag == null) return "STOP: equipment tag '" + EQUIPMENT_TAG + "' not loaded";
// half text width in model units, per character (measured on 2.5 mm text)
Func<string, double> halfW = s => {
  double w = 0;
  foreach (var ch in s ?? "") w += ch == 'W' || ch == 'M' ? 3.0 : char.IsUpper(ch) ? 2.0 : char.IsDigit(ch) ? 1.7 : ch == 'ø' || ch == 'Ø' ? 1.8 : ch == '-' || ch == '.' || ch == ' ' ? 1.0 : 1.6;
  return Math.Max(2.0, w) * TEXT_SCALE * k / 2; };
Func<XYZ, double> pu = q => q.DotProduct(R); Func<XYZ, double> pv = q => q.DotProduct(U);
Func<double, double, XYZ, XYZ> at = (u, v, refp) => refp + R * (u - pu(refp)) + U * (v - pv(refp));
// ---- obstacles ----
var boxes = new List<double[]>(); var texts = new List<double[]>(); var segs = new List<double[]>();
Action<BoundingBoxXYZ, List<double[]>> addBB = (bb, list) => { if (bb == null) return;
  list.Add(new[] { Math.Min(pu(bb.Min), pu(bb.Max)), Math.Min(pv(bb.Min), pv(bb.Max)), Math.Max(pu(bb.Min), pu(bb.Max)), Math.Max(pv(bb.Min), pv(bb.Max)) }); };
var tagged = new HashSet<long>();
var annFilter = new LogicalOrFilter(new List<ElementFilter> { new ElementClassFilter(typeof(IndependentTag)), new ElementClassFilter(typeof(SpatialElementTag)), new ElementClassFilter(typeof(TextNote)) });
foreach (var e in new FilteredElementCollector(document, view.Id).WherePasses(annFilter).ToElements()) {
  if (e is IndependentTag it) {
    foreach (var i in it.GetTaggedLocalElementIds()) tagged.Add(i.Value);
    var h = it.TagHeadPosition; double ew = halfW(it.TagText), eh = TEXT_H_MM * k / 2;
    var er = new[] { pu(h) - ew, pv(h) - eh, pu(h) + ew, pv(h) + eh }; boxes.Add(er); texts.Add(er);
  } else { var bb = e.get_BoundingBox(view); addBB(bb, boxes); addBB(bb, texts); }
}
var fixtures = new List<Element>(); var equipment = new List<Element>();
foreach (var bic in new[] { BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_PlumbingFixtures, BuiltInCategory.OST_PipeAccessory })
  foreach (var e in new FilteredElementCollector(document, view.Id).OfCategory(bic).WhereElementIsNotElementType().ToElements()) {
    addBB(e.get_BoundingBox(view), boxes);
    if (bic == BuiltInCategory.OST_PlumbingFixtures) fixtures.Add(e);
    if (bic == BuiltInCategory.OST_MechanicalEquipment) equipment.Add(e);
  }
foreach (Grid gr in new FilteredElementCollector(document, view.Id).OfClass(typeof(Grid)).Cast<Grid>()) {
  try { foreach (var gc in gr.GetCurvesInView(DatumExtentType.ViewSpecific, view))
    foreach (var ep in new[] { gc.GetEndPoint(0), gc.GetEndPoint(1) }) {
      var ctr = ep + (ep - gc.Evaluate(0.5, true)).Normalize() * 5 * k; double rr = 5.5 * k;
      boxes.Add(new[] { pu(ctr) - rr, pv(ctr) - rr, pu(ctr) + rr, pv(ctr) + rr }); } } catch { }
}
// Revit can list elements of other floors for a view (seen right after an undone dry run): keep only what lies in the view range
double zLow = double.NegativeInfinity, zTop = double.PositiveInfinity;
try { var rg = view.GetViewRange();
  if (document.GetElement(rg.GetLevelId(PlanViewPlane.ViewDepthPlane)) is Level lvD) zLow = lvD.ProjectElevation + rg.GetOffset(PlanViewPlane.ViewDepthPlane);
  if (document.GetElement(rg.GetLevelId(PlanViewPlane.TopClipPlane)) is Level lvT) zTop = lvT.ProjectElevation + rg.GetOffset(PlanViewPlane.TopClipPlane); } catch { }
Func<double, double, bool> inRange = (za, zb) => Math.Max(za, zb) > zLow - 0.01 && Math.Min(za, zb) < zTop + 0.01;
Func<Element, bool> pipeInRange = e => { var c = (e.Location as LocationCurve)?.Curve; return c != null && inRange(c.GetEndPoint(0).Z, c.GetEndPoint(1).Z); };
var pipes = new FilteredElementCollector(document, view.Id).OfClass(typeof(Autodesk.Revit.DB.Plumbing.Pipe)).Cast<Autodesk.Revit.DB.Plumbing.Pipe>().Where(p => pipeInRange(p)).ToList();
var vert = new List<Autodesk.Revit.DB.Plumbing.Pipe>();
foreach (var p in pipes) {
  var c = (p.Location as LocationCurve)?.Curve; if (c == null) continue;
  var a = c.GetEndPoint(0); var b = c.GetEndPoint(1);
  if (Math.Abs((b - a).Z) > 0.9 * c.Length) {
    double r = p.Diameter / 2 + 0.5 * k; boxes.Add(new[] { pu(a) - r, pv(a) - r, pu(a) + r, pv(a) + r });
    if (c.Length * ft >= RISER_MIN_MM) vert.Add(p);
  } else segs.Add(new[] { pu(a), pv(a), pu(b), pv(b) });
}
Func<double[], double[], bool> boxHit = (a, b) => a[0] < b[2] && b[0] < a[2] && a[1] < b[3] && b[1] < a[3];
Func<double[], double[], bool> segHit = (r, s) => {
  double x0 = s[0], y0 = s[1], dx = s[2] - s[0], dy = s[3] - s[1], q0 = 0, q1 = 1;
  double[] pp = { -dx, dx, -dy, dy }; double[] qq = { x0 - r[0], r[2] - x0, y0 - r[1], r[3] - y0 };
  for (int i = 0; i < 4; i++) {
    if (Math.Abs(pp[i]) < 1e-12) { if (qq[i] < 0) return false; }
    else { double tt = qq[i] / pp[i]; if (pp[i] < 0) { if (tt > q1) return false; if (tt > q0) q0 = tt; } else { if (tt < q0) return false; if (tt < q1) q1 = tt; } }
  }
  return true;
};
Func<double[], double[], bool> cross = (p, q) => {   // proper intersection of two segments
  Func<double, double, double, double, double, double, double> o = (ax, ay, bx, by, cx, cy) => (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
  double d1 = o(p[0], p[1], p[2], p[3], q[0], q[1]), d2 = o(p[0], p[1], p[2], p[3], q[2], q[3]);
  double d3 = o(q[0], q[1], q[2], q[3], p[0], p[1]), d4 = o(q[0], q[1], q[2], q[3], p[2], p[3]);
  return d1 * d2 < 0 && d3 * d4 < 0; };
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
double cutZ = double.NaN;
if (AVOID_LINKS) {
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
if (double.IsNaN(cutZ)) try { var vr0 = view.GetViewRange(); cutZ = ((document.GetElement(vr0.GetLevelId(PlanViewPlane.CutPlane)) as Level) ?? view.GenLevel).ProjectElevation + vr0.GetOffset(PlanViewPlane.CutPlane); } catch { }
// every redraw with large links visible is slow: template off and links hidden once, both back at the end
var linkCat = new ElementId(BuiltInCategory.OST_RvtLinks); var oldTemplate = view.ViewTemplateId; bool linksWereHidden = view.GetCategoryHidden(linkCat);
view.ViewTemplateId = ElementId.InvalidElementId; view.SetCategoryHidden(linkCat, true);
// cost of one candidate: 10 per clash (text on boxes/pipes/leaders, own leaders through text, symbols or across leaders)
// + 1 per linked wall/element under the text, so a wall is accepted before a real clash (0 = free)
Func<double[], double, double, bool> inside = (b, x, y) => x >= b[0] - 0.5 * k && x <= b[2] + 0.5 * k && y >= b[1] - 0.5 * k && y <= b[3] + 0.5 * k;  // symbol the leader starts at
Func<double[], List<double[]>, int> clashes = (rect, lead) =>
  10 * (boxes.Count(b => boxHit(rect, b)) + (AVOID_PIPES ? segs.Count(s => segHit(rect, s)) : 0)) + linkHits(rect)
  + 10 * lead.Sum(s => boxes.Count(b => segHit(b, s) && !inside(b, s[0], s[1])) + segs.Count(q => cross(s, q)));
Action<double[], List<double[]>> commit = (rect, lead) => { boxes.Add(rect); texts.Add(rect); segs.AddRange(lead); };
double g = GAP_MM * k, hh = TEXT_H_MM * k / 2, step = (TEXT_H_MM + 0.8) * k;
int nOverLink = 0; int nEq = 0; int nRiser = 0, nStacks = 0, nFix = 0, nForced = 0, nLeft = 0; var forced = new List<string>();
// ---- risers ----
if (riserTag != null) {
  Func<Autodesk.Revit.DB.Plumbing.Pipe, string> sysOf = p => p.get_Parameter(BuiltInParameter.RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM)?.AsString() ?? "";
  Func<Autodesk.Revit.DB.Plumbing.Pipe, XYZ> mid = p => (p.Location as LocationCurve).Curve.Evaluate(0.5, true);
  Func<Autodesk.Revit.DB.Plumbing.Pipe, string> label = p => sysOf(p) + "-ø" + Math.Round((p.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() ?? p.Diameter) * ft);
  Func<XYZ, XYZ, double> plan = (a, b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
  var risers = new List<List<Autodesk.Revit.DB.Plumbing.Pipe>>();   // one entry per riser position + system
  // a riser can change size between floors: the piece this plan cuts gives the tag, then the longest
  Func<Autodesk.Revit.DB.Plumbing.Pipe, int> cutHere = p => { var c = (p.Location as LocationCurve).Curve; double z0 = c.GetEndPoint(0).Z, z1 = c.GetEndPoint(1).Z;
    return !double.IsNaN(cutZ) && Math.Min(z0, z1) <= cutZ && Math.Max(z0, z1) >= cutZ ? 0 : 1; };
  foreach (var p in vert.OrderBy(cutHere).ThenByDescending(p => (p.Location as LocationCurve).Curve.Length)) {
    var grp = risers.FirstOrDefault(r => sysOf(r[0]) == sysOf(p) && plan(mid(r[0]), mid(p)) < SAME_RISER_MM / ft);
    if (grp == null) risers.Add(new List<Autodesk.Revit.DB.Plumbing.Pipe> { p }); else grp.Add(p);
  }
  risers = risers.Where(r => !r.Any(p => tagged.Contains(p.Id.Value))).ToList();
  var used = new HashSet<int>(); var stacks = new List<List<Autodesk.Revit.DB.Plumbing.Pipe>>();
  for (int i = 0; i < risers.Count; i++) {
    if (used.Contains(i)) continue; used.Add(i); var st = new List<Autodesk.Revit.DB.Plumbing.Pipe> { risers[i][0] };
    for (int j = i + 1; j < risers.Count; j++)
      if (!used.Contains(j) && !st.Any(q => sysOf(q) == sysOf(risers[j][0])) && plan(mid(risers[i][0]), mid(risers[j][0])) < STACK_MM / ft) { used.Add(j); st.Add(risers[j][0]); }
    stacks.Add(st);
  }
  foreach (var st in stacks) {
    if (nRiser + nFix + nEq + st.Count > MAX_TAGS || secs() > TIME_LIMIT_S) { nLeft += st.Count; continue; }
    int n = st.Count; var pts = st.Select(mid).ToList(); var us = pts.Select(pu).ToList(); var vs = pts.Select(pv).ToList();
    double hw = st.Max(p => halfW(label(p))); double vMid = vs.Average();
    // rows top-down in system order (supply above return) everywhere first; another order only if that has no clash-free spot
    var orders = new[] {
      Enumerable.Range(0, n).OrderBy(j => sysOf(st[j]), StringComparer.Ordinal).ToList(),
      Enumerable.Range(0, n).OrderByDescending(j => Math.Round(vs[j] * ft)).ThenBy(j => sysOf(st[j]), StringComparer.Ordinal).ToList(),
      Enumerable.Range(0, n).OrderByDescending(j => sysOf(st[j]), StringComparer.Ordinal).ToList() };
    int best = int.MaxValue; double[] bRect = null; List<double[]> bLead = null; double[] bRows = null; double bEu = 0, bHu = 0;
    foreach (var order in orders)
    foreach (var el in new[] { ELBOW_MM, ELBOW_MM + 4, ELBOW_MM + 8 })
      foreach (var shift in new[] { 0.0, 1, -1, 2, -2, 3, -3, 4, -4, 5, -5 }) // 4 and 5 rows away only to avoid a real clash
        foreach (var s in new[] { 1, -1 }) {
          if (best == 0 || (best < 10 && order != orders[0])) break;
          double outer = s > 0 ? us.Max() : us.Min(), eu = outer + s * el * k, hu = eu + s * (SHOULDER_MM * k + hw);
          double top = vMid + (n - 1) / 2.0 * step + (n == 1 ? 1.5 * k : 0) + shift * step;
          var rows = new double[n]; for (int r = 0; r < n; r++) rows[order[r]] = top - r * step;
          var rect = new[] { hu - hw - g, top - (n - 1) * step - hh - g, hu + hw + g, top + hh + g };
          var lead = new List<double[]>();
          for (int j = 0; j < n; j++) { lead.Add(new[] { us[j], vs[j], eu, rows[j] }); lead.Add(new[] { eu, rows[j], hu - s * hw, rows[j] }); }
          bool selfCross = false; for (int a = 0; a < lead.Count; a++) for (int b = a + 1; b < lead.Count; b++) if (cross(lead[a], lead[b])) selfCross = true;
          if (selfCross) continue;
          int cl = clashes(rect, lead) + (Math.Abs(shift) > 3 ? 5 : 0);
          if (cl < best) { best = cl; bRect = rect; bLead = lead; bRows = rows; bEu = eu; bHu = hu; }
        }
    if (bRect == null) { nLeft += n; continue; }
    if (bRect != null && linkHits(bRect) > 0) nOverLink++;
    if (best >= 10) { nForced++; forced.Add(string.Join("/", st.Select(label)) + " (riser " + st[0].Id.Value + ")"); }
    for (int j = 0; j < n; j++) {
      var tag = IndependentTag.Create(document, riserTag.Id, view.Id, new Reference(st[j]), true, TagOrientation.Horizontal, pts[j]);
      tag.LeaderEndCondition = LeaderEndCondition.Attached;
      tag.TagHeadPosition = at(bHu, bRows[j], pts[j]) - U * (ATTACH_DY_MM * k);
      try { tag.SetLeaderElbow(tag.GetTaggedReferences().First(), at(bEu, bRows[j], pts[j])); } catch { }
    }
    commit(bRect, bLead); nRiser += n; if (n > 1) nStacks++;
  }
}
// ---- fixtures ----
if (fixTag != null) {
  var todo = fixtures.Where(f => !tagged.Contains(f.Id.Value) && (string.IsNullOrEmpty(FIXTURE_FAMILY_CONTAINS)
    || ((document.GetElement(f.GetTypeId()) as ElementType)?.FamilyName ?? "").Contains(FIXTURE_FAMILY_CONTAINS))).ToList();
  // read every outline first, then create every tag: an outline read after a change redraws the model
  var fixBoxes = todo.Select(f => Tuple.Create(f, f.get_BoundingBox(view))).Where(x => x.Item2 != null).ToList();
  var fixTags = new List<Tuple<Element, BoundingBoxXYZ, IndependentTag>>();
  foreach (var x in fixBoxes) {
    if (nRiser + fixTags.Count + 1 > MAX_TAGS || secs() > TIME_LIMIT_S) { nLeft++; continue; }
    var nt = IndependentTag.Create(document, fixTag.Id, view.Id, new Reference(x.Item1), true, TagOrientation.Horizontal, (x.Item2.Min + x.Item2.Max) / 2);
    nt.LeaderEndCondition = LeaderEndCondition.Attached; fixTags.Add(Tuple.Create(x.Item1, x.Item2, nt));
  }
  if (fixTags.Count > 0) document.Regenerate();
  var fixTexts = fixTags.Select(x => (string.IsNullOrEmpty(FIXTURE_TEXT_PARAM) ? null
    : document.GetElement(x.Item1.GetTypeId())?.LookupParameter(FIXTURE_TEXT_PARAM)?.AsString() ?? x.Item1.LookupParameter(FIXTURE_TEXT_PARAM)?.AsString()) ?? x.Item3.TagText).ToList();
  for (int fi = 0; fi < fixTags.Count; fi++) {
    var f = fixTags[fi].Item1; var bb = fixTags[fi].Item2; var tag = fixTags[fi].Item3; string txt = fixTexts[fi];
    var cp = (bb.Min + bb.Max) / 2; double cu = pu(cp), cv = pv(cp);
    double fu = Math.Abs(pu(bb.Max) - pu(bb.Min)) / 2;
    double hw = halfW(txt);
    int best = int.MaxValue; double[] bRect = null; List<double[]> bLead = null; double bHu = 0, bRow = 0;
    foreach (var du in new[] { 5.0, 8, 12, 16, 20 })
      foreach (var dv in new[] { 1.6, -1.6, 4.5, -4.5, 0, 7.5, -7.5, 10.5, -10.5 })
        foreach (var s in new[] { 1, -1 }) {
          if (best == 0) break;
          double start = cu + s * (fu + du * k), hu = start + s * hw, row = cv + dv * k;
          var rect = new[] { hu - hw - g, row - hh - g, hu + hw + g, row + hh + g };
          var lead = new List<double[]> { new[] { cu, cv, start, row } };
          int cl = clashes(rect, lead);
          if (cl < best) { best = cl; bRect = rect; bLead = lead; bHu = hu; bRow = row; }
        }
    if (bRect != null && linkHits(bRect) > 0) nOverLink++;
    if (best >= 10) { nForced++; forced.Add("'" + txt + "' (fixture " + f.Id.Value + ")"); }
    tag.TagHeadPosition = at(bHu, bRow, cp) - U * (ATTACH_DY_FIXTURE_MM * k);
    commit(bRect, bLead); nFix++;
  }
}
// ---- mechanical equipment ----
if (eqTag != null) {
  // make all tags first, then read their texts: reading a text right after each new tag redraws the model every time
  var eqTags = new List<Tuple<Element, IndependentTag>>();
  var eqBoxes = equipment.Where(x => !tagged.Contains(x.Id.Value)).ToDictionary(x => x.Id.Value, x => x.get_BoundingBox(view));
  foreach (var f in equipment.Where(x => !tagged.Contains(x.Id.Value))) {
    var fb = eqBoxes[f.Id.Value]; if (fb == null) continue;
    if (nRiser + nFix + eqTags.Count + 1 > MAX_TAGS || secs() > TIME_LIMIT_S) { nLeft++; continue; }
    var nt = IndependentTag.Create(document, eqTag.Id, view.Id, new Reference(f), true, TagOrientation.Horizontal, (fb.Min + fb.Max) / 2);
    nt.LeaderEndCondition = LeaderEndCondition.Attached; eqTags.Add(Tuple.Create(f, nt));
  }
  if (eqTags.Count > 0) document.Regenerate();
  var eqTexts = eqTags.Select(x => x.Item2.TagText).ToList();
  for (int ei = 0; ei < eqTags.Count; ei++) {
    var f = eqTags[ei].Item1; var tag = eqTags[ei].Item2;
    var bb = eqBoxes[f.Id.Value]; var cp = (bb.Min + bb.Max) / 2; double cu = pu(cp), cv = pv(cp);
    double fu = Math.Abs(pu(bb.Max) - pu(bb.Min)) / 2, fv = Math.Abs(pv(bb.Max) - pv(bb.Min)) / 2;
    var lp = (f.Location as LocationPoint)?.Point; double au = lp != null ? pu(lp) : cu, av = lp != null ? pv(lp) : cv; // the attached leader ends at the insertion point
    string txt = eqTexts[ei]; double hw = halfW(txt);
    int best = int.MaxValue; double[] bRect = null; List<double[]> bLead = null; double bHu = 0, bRow = 0; bool bSide = false;
    var cands = new List<Tuple<double, double, double[], int>>(); // head u, row, leader, penalty (0 = preferred side)
    foreach (var extra in new[] { 0.0, 3, 6 })
      foreach (var s in new[] { 1, -1 }) {
        foreach (var du in new[] { 0.0, -0.5, 0.5 }) { // above / below: over the leader point (straight leader) first
          double hu = au + EQUIP_DX_MM * k + du * fu, row = cv + s * (fv + (EQUIP_GAP_MM + extra) * k + hh);
          cands.Add(Tuple.Create(hu, row, new[] { au, cv + s * fv, hu, row - s * hh }, (fu >= fv ? 0 : 1) + (du != 0 ? 2 : 0))); }
        { double hu = cu + s * (fu + (EQUIP_GAP_MM + extra) * k + hw); // beside, level with the leader point
          cands.Add(Tuple.Create(hu, av, new[] { cu + s * fu, av, hu - s * hw, av }, fu >= fv ? 1 : 0)); }
      }
    foreach (var c in cands.OrderBy(x => x.Item4)) {
      if (best == 0) break;
      var rect = new[] { c.Item1 - hw - g, c.Item2 - hh - g, c.Item1 + hw + g, c.Item2 + hh + g };
      var lead = new List<double[]> { c.Item3 };
      int cl = clashes(rect, lead);
      if (cl < best) { best = cl; bRect = rect; bLead = lead; bHu = c.Item1; bRow = c.Item2; bSide = c.Item3[1] == c.Item3[3]; }
    }
    if (bRect != null && linkHits(bRect) > 0) nOverLink++;
    if (best >= 10) { nForced++; forced.Add("'" + txt + "' (equipment " + f.Id.Value + ")"); }
    tag.TagHeadPosition = at(bHu, bRow, cp) - U * ((bSide ? 0.05 : ATTACH_DY_MM) * k); // text beside: this keeps the leader level
    commit(bRect, bLead); nEq++;
  }
}
view.SetCategoryHidden(linkCat, linksWereHidden); view.ViewTemplateId = oldTemplate;
var sb = new System.Text.StringBuilder();
sb.AppendLine("View: " + view.Name + " 1:" + view.Scale);
sb.AppendLine(linkReport);
sb.AppendLine("riser tags: " + nRiser + " (" + nStacks + " stacks) | fixture tags: " + nFix + " | equipment tags: " + nEq + " | text over a linked element: " + nOverLink + " | placed with a clash: " + nForced + " | left: " + nLeft + (nLeft > 0 ? " -> run again" : ""));
foreach (var s in forced.Take(25)) sb.AppendLine("  check by eye: " + s);
sb.AppendLine("time: " + secs().ToString("0.0") + " s");
return sb.ToString();
