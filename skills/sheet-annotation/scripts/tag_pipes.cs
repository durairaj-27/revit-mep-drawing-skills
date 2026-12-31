// tag_pipes.cs - tag pipes in one plan view where the size changes.
// Connected pipes of the same system and size (through tees, elbows, valves) form one "size zone";
// each zone gets ONE tag. A branch that keeps the same size is not tagged again.
// Parallel pipes of different systems running together (VF+VR, BK+BC+BV) get ONE stacked label group
// on one side, each line with its own leader - like a hand-drawn plan.
// Runs inside send_code_to_revit (mode modify). `document` is in scope. Returns a report string.
// ===== INPUTS =====
string VIEW_NAME = "";                               // plan view to annotate ("" = active view)
string PIPE_TAG = "CW_TAG_Pipe_SystemAbbreviation";  // tag family (or type) name; "" = most used pipe tag in the model
double MIN_ZONE_MM = 500;  // model mm: zones with less horizontal pipe than this get no tag (short stubs)
double MIN_HOST_MM = 300;  // model mm: the pipe that carries the tag must be at least this long
bool PAIRS = true;         // stack the labels of parallel pipes of different systems (VF+VR, BK+BC+BV)
int MAX_STACK = 3;         // at most this many lines in one stack
bool STACK_SAME_SIZE = true; // a stack also labels the pipes beside the size change whose size did not change (complete stack)
double PAIR_MM = 300;      // model mm: max distance from the host pipe to a pipe in its stack
double PARTNER_MIN_MM = 100; // model mm: a pipe this short can still get its line in a stack
bool RETRY = true;         // zones with no free space get a second try: more positions, longer leaders
double LEADER_MM = 2;      // paper mm of visible leader between pipe and text (pipes running up/down the sheet)
double SHOULDER_MM = 4;    // paper mm: pipes running across get a leader up/down this far, then a shoulder into the text
double CHAR_MM = 2.0;      // paper mm per character. Revit CENTRES the text on the tag head (measured from an export,
double TEXT_H_MM = 3.4;    //   not from the tag bounding box, which is wrong for tags). Calibrate with check_tags_image.cs.
double GAP_MM = 1.0;       // paper mm clearance around the text
double ATTACH_DY_MM = 0.51; // Revit attaches the leader this far ABOVE the tag head: heads are set this much lower so shoulders are level
                           //   (measured on exports: 0 -> rises 0.5 mm, 0.48 -> rises 1 px, 0.54 -> drops 1 px at 8000 px export). Depends on the tag family.
string[] SYSTEM_ORDER = { "VF", "VR", "BK", "BV", "BC" }; // stack rows read top-down in this order (other systems after, alphabetically)
double[] NEAR_CHANGE_MM = { 300, 200, 400, 150, 450, 100, 500 }; // model mm from the size change (reducer) along the new size: tag positions tried in this order
bool AVOID_PIPES = true;   // keep tag text off other pipes
bool AVOID_LINKS = true;   // keep tag text off linked walls, columns, doors, windows, stairs (architecture/structure links)
double MAIN_FROM_MM = 28;    // main pipes: outside diameter from this size get a tag only where a full supply/return stack fits beside the pipe, else they are skipped and listed (0 = never skip)
double BRANCH_MIN_MM = 1500; // a branch that leaves a tee in the SAME size gets its own tag from this length (0 = only tag size changes)
bool REPLACE_TAGS = false;   // true = redo the view: delete its tags of this tag type first (also ones moved by hand, so ask the user)
bool PAST_ENDS = false;      // true = last resort: put a stack past the end of a short pipe, with bent leaders back to it (they run over the joint and the neighbouring pipes)
bool TEXT_OVER_LINKS = true; // a spot near the size change with text over a linked wall beats a clear spot far away; false = never over linked elements
BuiltInCategory[] LINK_CATEGORIES = { BuiltInCategory.OST_Walls, BuiltInCategory.OST_Columns, BuiltInCategory.OST_StructuralColumns,
  BuiltInCategory.OST_Doors, BuiltInCategory.OST_Windows, BuiltInCategory.OST_Stairs }; // linked categories that are obstacles
int MAX_TAGS = 44;         // per call: >50 changes need a plan (dry run first, then e.g. 200). Usually 82 tags take 1 s; if Revit needs ~2 s per tag, use 20. Re-run until "left: 0".
double TIME_LIMIT_S = 35;  // per call: stop placing after this many seconds (re-run continues where it stopped)
// ==================
var t0 = DateTime.Now; Func<double> secs = () => (DateTime.Now - t0).TotalSeconds; // Stopwatch reads 0 inside the bridge
double ft = 304.8;
var view = string.IsNullOrEmpty(VIEW_NAME) ? document.ActiveView as ViewPlan
  : new FilteredElementCollector(document).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().FirstOrDefault(x => !x.IsTemplate && x.Name == VIEW_NAME);
if (view == null) return "STOP: plan view '" + VIEW_NAME + "' not found";
double k = view.Scale / ft; // paper mm -> model feet
XYZ R = view.RightDirection, U = view.UpDirection;

// --- tag type ---
var pipeTagTypes = new FilteredElementCollector(document).OfCategory(BuiltInCategory.OST_PipeTags).WhereElementIsElementType()
  .OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().ToList();
FamilySymbol tagType = null;
if (!string.IsNullOrEmpty(PIPE_TAG)) tagType = pipeTagTypes.FirstOrDefault(s => s.FamilyName == PIPE_TAG) ?? pipeTagTypes.FirstOrDefault(s => s.Name == PIPE_TAG);
if (tagType == null) {
  var used = new FilteredElementCollector(document).OfClass(typeof(IndependentTag)).Cast<IndependentTag>()
    .Where(t => t.Category != null && t.Category.Id.Value == (long)BuiltInCategory.OST_PipeTags)
    .GroupBy(t => t.GetTypeId().Value).OrderByDescending(g => g.Count()).FirstOrDefault();
  if (used != null) tagType = document.GetElement(new ElementId(used.Key)) as FamilySymbol;
}
if (tagType == null) return "STOP: no pipe tag type in the model";

// --- pipes in view ---
// Revit can list elements of other floors for a view (seen right after an undone dry run): keep only what lies in the view range
double zLow = double.NegativeInfinity, zTop = double.PositiveInfinity;
try { var rg = view.GetViewRange();
  if (document.GetElement(rg.GetLevelId(PlanViewPlane.ViewDepthPlane)) is Level lvD) zLow = lvD.ProjectElevation + rg.GetOffset(PlanViewPlane.ViewDepthPlane);
  if (document.GetElement(rg.GetLevelId(PlanViewPlane.TopClipPlane)) is Level lvT) zTop = lvT.ProjectElevation + rg.GetOffset(PlanViewPlane.TopClipPlane); } catch { }
Func<double, double, bool> inRange = (za, zb) => Math.Max(za, zb) > zLow - 0.01 && Math.Min(za, zb) < zTop + 0.01;
Func<Element, bool> pipeInRange = e => { var c = (e.Location as LocationCurve)?.Curve; return c != null && inRange(c.GetEndPoint(0).Z, c.GetEndPoint(1).Z); };
var pipes = new FilteredElementCollector(document, view.Id).OfClass(typeof(Autodesk.Revit.DB.Plumbing.Pipe)).Cast<Autodesk.Revit.DB.Plumbing.Pipe>().Where(p => pipeInRange(p)).ToList();
var byId = new Dictionary<long, Autodesk.Revit.DB.Plumbing.Pipe>();
var crv = new Dictionary<long, Curve>(); var sys = new Dictionary<long, string>(); var dia = new Dictionary<long, double>();
var horiz = new HashSet<long>();
foreach (var p in pipes) {
  var c = (p.Location as LocationCurve)?.Curve; if (c == null) continue;
  long id = p.Id.Value; byId[id] = p; crv[id] = c; dia[id] = p.Diameter;
  sys[id] = p.get_Parameter(BuiltInParameter.RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM)?.AsString() ?? "";
  var d = c.GetEndPoint(1) - c.GetEndPoint(0);
  if (Math.Abs(d.Z) < 0.3 * c.Length) horiz.Add(id);
}
Func<long, XYZ> dir2 = id => { var d = crv[id].GetEndPoint(1) - crv[id].GetEndPoint(0); return new XYZ(d.X, d.Y, 0).Normalize(); };
Func<long, XYZ> dir3 = id => (crv[id].GetEndPoint(1) - crv[id].GetEndPoint(0)).Normalize();
Func<long, string> label = id => sys[id] + "-ø" + Math.Round((byId[id].get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() ?? dia[id]) * ft);
Func<long, double> odMm = id => Math.Round((byId[id].get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)?.AsDouble() ?? dia[id]) * ft);
Func<long, int> sysRank = id => { int ix = Array.IndexOf(SYSTEM_ORDER, sys[id]); return ix < 0 ? SYSTEM_ORDER.Length : ix; };

// --- size zones: join connected pipes of the same system and size, in any direction ---
var parent = new Dictionary<long, long>(); foreach (var id in crv.Keys) parent[id] = id;
Func<long, long> find = x => { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; };
var boundary = new HashSet<long>(); // pipes next to a size change of the same system
var sameSizeBranch = new HashSet<long>();
var changeAt = new List<Tuple<long, XYZ>>(); // (pipe, its connector at a size change) - a pipe can have one at each end
foreach (var p in pipes) {
  long a = p.Id.Value; if (!crv.ContainsKey(a)) continue;
  foreach (Connector c in p.ConnectorManager.Connectors) {
    if (!c.IsConnected) continue;
    foreach (Connector r in c.AllRefs) {
      var o = r.Owner; if (o == null || o.Id.Value == a) continue;
      var nb = new List<long>();
      if (o is Autodesk.Revit.DB.Plumbing.Pipe) nb.Add(o.Id.Value);
      else if (o is FamilyInstance fi && fi.MEPModel != null && fi.MEPModel.ConnectorManager != null && o.Category != null
        && (o.Category.Id.Value == (long)BuiltInCategory.OST_PipeFitting || o.Category.Id.Value == (long)BuiltInCategory.OST_PipeAccessory)) {
        foreach (Connector fc in fi.MEPModel.ConnectorManager.Connectors) {
          if (!fc.IsConnected) continue;
          foreach (Connector r2 in fc.AllRefs) if (r2.Owner is Autodesk.Revit.DB.Plumbing.Pipe && r2.Owner.Id.Value != a) nb.Add(r2.Owner.Id.Value);
        }
      }
      // size change for pipe a at this connector: if a pipe continues a's run straight through the fitting, compare with that one;
      // otherwise (a is a branch off a tee, or turns at an elbow) compare with the pipes it meets. A smaller branch leaving a tee is
      // therefore a change for the branch, not for the main that runs on at the same size.
      var same = nb.Where(b => parent.ContainsKey(b) && sys[a] == sys[b]).Distinct().ToList();
      Func<long, bool> differs = b => Math.Abs(dia[a] - dia[b]) > 0.002;
      var runOn = same.Where(b => dir3(a).CrossProduct(dir3(b)).GetLength() < 0.05).ToList();
      if (runOn.Count > 0 ? runOn.Any(differs) : same.Any(differs)) { boundary.Add(a); changeAt.Add(Tuple.Create(a, c.Origin)); }
      // at a tee the pipe that does not run on is the branch: in the same size it is a zone of its own, starting at the tee
      bool tee = BRANCH_MIN_MM > 0 && same.Count > 1;
      if (tee && runOn.Count == 0 && !same.Any(differs)) { sameSizeBranch.Add(a); changeAt.Add(Tuple.Create(a, c.Origin)); }
      foreach (var b in same) { if (differs(b) || (tee && !runOn.Contains(b))) continue; var ra = find(a); var rb = find(b); if (ra != rb) parent[ra] = rb; }
    }
  }
}
var zones = crv.Keys.GroupBy(id => find(id)).ToDictionary(z => z.Key, z => z.ToList());

// --- obstacles (boxes and segments in view u,v, model units) ---
Func<XYZ, double> pu = q => q.DotProduct(R); Func<XYZ, double> pv = q => q.DotProduct(U);
var boxes = new List<double[]>();   // text must not touch these
var texts = new List<double[]>();   // text of tags (leaders must not cross these)
Action<BoundingBoxXYZ, List<double[]>> addBB = (bb, list) => {
  if (bb == null) return;
  double u0 = Math.Min(pu(bb.Min), pu(bb.Max)), u1 = Math.Max(pu(bb.Min), pu(bb.Max));
  double v0 = Math.Min(pv(bb.Min), pv(bb.Max)), v1 = Math.Max(pv(bb.Min), pv(bb.Max));
  list.Add(new[] { u0, v0, u1, v1 });
};
var annFilter = new LogicalOrFilter(new List<ElementFilter> { new ElementClassFilter(typeof(IndependentTag)), new ElementClassFilter(typeof(SpatialElementTag)), new ElementClassFilter(typeof(TextNote)) });
var taggedPipes = new HashSet<long>();
var oldTags = REPLACE_TAGS ? new FilteredElementCollector(document, view.Id).OfClass(typeof(IndependentTag)).Where(t => t.GetTypeId() == tagType.Id).Select(t => t.Id).ToList() : new List<ElementId>();
var oldSet = new HashSet<ElementId>(oldTags);
foreach (var e in new FilteredElementCollector(document, view.Id).WherePasses(annFilter).ToElements()) {
  if (oldSet.Contains(e.Id)) continue;
  var bb = e.get_BoundingBox(view); addBB(bb, boxes); addBB(bb, texts);
  if (e is IndependentTag it) {
    foreach (var i in it.GetTaggedLocalElementIds()) taggedPipes.Add(i.Value);
    // the tag's bounding box under-reports the text: add the text box estimated from head + text length
    var h = it.TagHeadPosition; double ew = (it.TagText ?? "").Length * CHAR_MM * k / 2, eh = TEXT_H_MM * k / 2;
    var er = new[] { pu(h) - ew, pv(h) - eh, pu(h) + ew, pv(h) + eh }; boxes.Add(er); texts.Add(er);
  }
}
foreach (var bic in new[] { BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_PlumbingFixtures, BuiltInCategory.OST_PipeAccessory })
  foreach (var e in new FilteredElementCollector(document, view.Id).OfCategory(bic).WhereElementIsNotElementType().ToElements()) addBB(e.get_BoundingBox(view), boxes);
// grid bubbles (~10 mm circles at the visible grid ends) are obstacles too
foreach (Grid gr in new FilteredElementCollector(document, view.Id).OfClass(typeof(Grid)).Cast<Grid>()) {
  try {
    foreach (var gc in gr.GetCurvesInView(DatumExtentType.ViewSpecific, view))
      foreach (var ep in new[] { gc.GetEndPoint(0), gc.GetEndPoint(1) }) {
        var dirOut = (ep - gc.Evaluate(0.5, true)).Normalize(); var ctr = ep + dirOut * 5 * k; double rr = 5.5 * k;
        boxes.Add(new[] { pu(ctr) - rr, pv(ctr) - rr, pu(ctr) + rr, pv(ctr) + rr });
      }
  } catch { }
}
var segs = new List<double[]>();    // pipes + leaders: text must not cross these
foreach (var id in crv.Keys) {
  var a = crv[id].GetEndPoint(0); var b = crv[id].GetEndPoint(1);
  if (horiz.Contains(id)) segs.Add(new[] { pu(a), pv(a), pu(b), pv(b) });
  else { double r = dia[id] / 2 + 0.5 * k; boxes.Add(new[] { pu(a) - r, pv(a) - r, pu(a) + r, pv(a) + r }); } // riser = small box
}
Func<double[], double[], bool> boxHit = (a, b) => a[0] < b[2] && b[0] < a[2] && a[1] < b[3] && b[1] < a[3];
Func<double[], double[], bool> segHit = (r, s) => { // Liang-Barsky: does segment s cross rectangle r
  double x0 = s[0], y0 = s[1], dx = s[2] - s[0], dy = s[3] - s[1], q0 = 0, q1 = 1;
  double[] pp = { -dx, dx, -dy, dy }; double[] qq = { x0 - r[0], r[2] - x0, y0 - r[1], r[3] - y0 };
  for (int i = 0; i < 4; i++) {
    if (Math.Abs(pp[i]) < 1e-12) { if (qq[i] < 0) return false; }
    else { double tt = qq[i] / pp[i]; if (pp[i] < 0) { if (tt > q1) return false; if (tt > q0) q0 = tt; } else { if (tt < q0) return false; if (tt < q1) q1 = tt; } }
  }
  return true;
};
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
bool overLinks = false; int nOver = 0; // overLinks: text may cross linked elements (retry pass only)
Func<double[], bool> free = r => !boxes.Any(b => boxHit(r, b)) && (!AVOID_PIPES || !segs.Any(s => segHit(r, s))) && (overLinks || linkHits(r) == 0);
var leads = new List<double[]>(); // leaders are horizontal or vertical: a thin box around one finds the others that cross it
Func<double[], double[]> thin = s => new[] { Math.Min(s[0], s[2]) - 1e-3, Math.Min(s[1], s[3]) - 1e-3, Math.Max(s[0], s[2]) + 1e-3, Math.Max(s[1], s[3]) + 1e-3 };
bool alongOk = false; // last resort only: better a leader along a pipe than a missing tag
var pipeSegs = segs.ToList(); // the pipes only: segs also collects the leaders
// a leader that runs along a pipe (closer than 0.8 paper mm, for more than 1 paper mm) cannot be told from it
Func<double[], double[], bool> runsAlong = (l, q) => {
  double lx = l[2] - l[0], ly = l[3] - l[1], ll = Math.Sqrt(lx * lx + ly * ly), qx = q[2] - q[0], qy = q[3] - q[1], ql = Math.Sqrt(qx * qx + qy * qy);
  if (ll < 1e-6 || ql < 1e-6) return false; lx /= ll; ly /= ll;
  if (Math.Abs(lx * qy - ly * qx) / ql > 0.1) return false;
  if (Math.Abs((q[0] - l[0]) * ly - (q[1] - l[1]) * lx) > 0.8 * k) return false;
  double q0 = (q[0] - l[0]) * lx + (q[1] - l[1]) * ly, q1 = (q[2] - l[0]) * lx + (q[3] - l[1]) * ly;
  return Math.Min(ll, Math.Max(q0, q1)) - Math.Max(0, Math.Min(q0, q1)) > 1.0 * k; };
Func<List<double[]>, bool> leadersFree = L => L.All(s => !texts.Any(b => segHit(b, s)) && !leads.Any(o => segHit(thin(s), o)) && (alongOk || !pipeSegs.Any(q => runsAlong(s, q))));

// --- helpers to create tags ---
Func<double, double, XYZ, XYZ> at = (u, v, refp) => refp + R * (u - pu(refp)) + U * (v - pv(refp)); // (u,v) at refp's height
var made = new List<Tuple<long, XYZ>>(); // (pipe, leader point) of every tag made - for the distance report
var queue = new List<Tuple<long, XYZ, XYZ, XYZ>>(); // tags to make: pipe, leader point, text position, elbow
Action<long, XYZ, XYZ, XYZ> mk = (id, on, head, elbow) => { made.Add(Tuple.Create(id, on)); queue.Add(Tuple.Create(id, on, head, elbow)); };
// Tags are made at the end, one by one. Don't copy tags to save time: copying makes and deletes helper elements,
// and a bridge that checks deletions then refuses the change.
Action makeTags = () => {
  foreach (var q in queue) {
    var tag = IndependentTag.Create(document, tagType.Id, view.Id, new Reference(byId[q.Item1]), true, TagOrientation.Horizontal, q.Item2);
    tag.LeaderEndCondition = LeaderEndCondition.Attached;
    tag.TagHeadPosition = q.Item3 - U * (ATTACH_DY_MM * k);
    if (q.Item4 != null) { try { tag.SetLeaderElbow(tag.GetTaggedReferences().First(), q.Item4); } catch { } }
  }
};
Action<double[], List<double[]>> commit = (rect, lead) => { if (overLinks && linkHits(rect) > 0) nOver++; boxes.Add(rect); texts.Add(rect); segs.AddRange(lead); leads.AddRange(lead); };
double g = GAP_MM * k, hh = TEXT_H_MM * k / 2, step = (TEXT_H_MM + 0.8) * k;
var ts = new[] { 0.5, 0.35, 0.65, 0.2, 0.8 };
var LDS = new[] { LEADER_MM }; var SHS = new[] { SHOULDER_MM }; bool wide = false; bool nearOnly = false; bool pastEnds = false; // widened in the retry pass; nearOnly = retry tries near-change spots first

// positions (curve parameter 0..1) on a host pipe: next to its size change first (NEAR_CHANGE_MM), then the general ones
var zoneChg = zones.ToDictionary(z => z.Key, z => new List<XYZ>()); foreach (var ca in changeAt) zoneChg[find(ca.Item1)].Add(ca.Item2);
Func<XYZ, XYZ, double> plan = (p1, p2) => Math.Sqrt((p1.X - p2.X) * (p1.X - p2.X) + (p1.Y - p2.Y) * (p1.Y - p2.Y));
Func<long, List<double>> nearTs = host => { // the zone's size change may sit on a short drop/elbow next to the host: measure from it in plan
  var res = new List<double>(); var chg = zoneChg[find(host)]; if (chg.Count == 0) return res;
  var c = crv[host]; double L = c.Length; XYZ e0 = c.GetEndPoint(0), e1 = c.GetEndPoint(1);
  double m0 = chg.Min(q => plan(q, e0)), m1 = chg.Min(q => plan(q, e1)); bool atStart = m0 <= m1; double m = Math.Min(m0, m1);
  if (m > 1000 / ft) return res; // no size change near either end of this pipe
  foreach (var mm in NEAR_CHANGE_MM) { double along = mm / ft - m; if (along < 30 / ft || along >= L) continue; res.Add(atStart ? along / L : 1 - along / L); }
  if (res.Count == 0) // the pipe starts too far from the change for the window: get as close as the pipe allows
    foreach (var mm in new[] { 50.0, 100, 150, 200 }) { double along = mm / ft; if (along >= L - 30 / ft) continue; res.Add(atStart ? along / L : 1 - along / L); }
  return res;
};
// one tag on one pipe
// further along the pipe, but still as near to the size change as there is room
Func<long, List<double>> farTs = host => {
  var res = new List<double>(); var chg = zoneChg[find(host)]; if (!wide || chg.Count == 0) return res;
  var c = crv[host]; double L = c.Length, m0 = chg.Min(q => plan(q, c.GetEndPoint(0))), m1 = chg.Min(q => plan(q, c.GetEndPoint(1))), m = Math.Min(m0, m1);
  for (double mm = 600; mm <= 4000; mm += 100) { double along = mm / ft - m; if (along < 30 / ft || along >= L) continue; res.Add(m0 <= m1 ? along / L : 1 - along / L); }
  return res;
};
Func<long, bool> trySingle = host => {
  var c = crv[host]; string txt = label(host); double hw = txt.Length * CHAR_MM * k / 2;
  var d = dir2(host); bool alongV = Math.Abs(d.DotProduct(U)) > Math.Abs(d.DotProduct(R));
  var near = nearTs(host); var tlist = near.Count > 0 && (!wide || nearOnly) ? near : near.Concat(farTs(host)).Concat(ts).ToList();
  foreach (var t in tlist) {
    XYZ pm = c.Evaluate(t, true); double cu = pu(pm), cv = pv(pm);
    if (alongV) {
      foreach (var ld in LDS) foreach (var s in new[] { 1, -1 }) {
        double hu = cu + s * (ld * k + hw);
        var rect = new[] { hu - hw - g, cv - hh - g, hu + hw + g, cv + hh + g };
        var lead = new List<double[]> { new[] { cu, cv, hu - s * hw, cv } };
        if (!free(rect) || !leadersFree(lead)) continue;
        mk(host, pm, at(hu, cv, pm), null); commit(rect, lead); return true;
      }
    } else {
      foreach (var sh in SHS) foreach (var sv in new[] { 1, -1 }) foreach (var su in new[] { 1, -1 }) {
        double row = cv + sv * sh * k, hu = cu + su * (1.5 * k + hw);
        var rect = new[] { hu - hw - g, row - hh - g, hu + hw + g, row + hh + g };
        var lead = new List<double[]> { new[] { cu, cv, cu, row }, new[] { cu, row, hu - su * hw, row } };
        if (!free(rect) || !leadersFree(lead)) continue;
        mk(host, pm, at(hu, row, pm), at(cu, row, pm)); commit(rect, lead); return true;
      }
    }
  }
  return false;
};

// a stacked label group (2-3 lines) on parallel pipes of different systems, host first in the list
Func<List<long>, bool, bool> tryGroupAt = (grp, strictOrder) => {
  long a = grp[0]; var c = crv[a]; var d = dir2(a); bool alongV = Math.Abs(d.DotProduct(U)) > Math.Abs(d.DotProduct(R));
  int n = grp.Count; double hw = grp.Max(i => label(i).Length) * CHAR_MM * k / 2;
  var c0 = c.GetEndPoint(0); var cd = c.GetEndPoint(1) - c0; double cl2 = cd.X * cd.X + cd.Y * cd.Y;
  Func<XYZ, double> tOn = q => ((q - c0).X * cd.X + (q - c0).Y * cd.Y) / cl2;
  double lo = 0, hi = 1; // part of the host that has every other pipe beside it
  foreach (var id in grp.Skip(1)) {
    double ta = tOn(crv[id].GetEndPoint(0)), tb = tOn(crv[id].GetEndPoint(1));
    lo = Math.Max(lo, Math.Min(ta, tb)); hi = Math.Min(hi, Math.Max(ta, tb));
  }
  double mg = Math.Min(0.05, (hi - lo) / 4); lo += mg; hi -= mg; if (hi <= lo) return false;
  // alongV: where a row lies past the end of a short pipe, its leader starts at the nearest point ON the pipe and bends once into the row
  Func<long, double, double> clampV = (id, v) => { double a0 = pv(crv[id].GetEndPoint(0)), a1 = pv(crv[id].GetEndPoint(1)), m = Math.Min(0.05, Math.Abs(a1 - a0) / 4);
    return Math.Max(Math.Min(a0, a1) + m, Math.Min(Math.Max(a0, a1) - m, v)); };
  var nearG = nearTs(a).Where(t => t >= lo && t <= hi).ToList();
  var tlist = nearTs(a).Count > 0 && (!wide || nearOnly) ? nearG : nearG.Concat(farTs(a).Where(t => t >= lo && t <= hi)).Concat(ts.Select(t => lo + t * (hi - lo))).ToList();
  var nearSet = new HashSet<double>(nearG); var chgA = zoneChg[find(a)];
  foreach (var tq in tlist) {
    XYZ pa = c.Evaluate(tq, true);
    var pts = new List<XYZ>(); bool ok = true;
    foreach (var id in grp) { // the point on each pipe beside pa (must not be clamped to a pipe end)
      var pr = crv[id].Project(pa); if (pr == null) { ok = false; break; }
      var off = pr.XYZPoint - pa; if (Math.Abs(off.X * d.X + off.Y * d.Y) > 0.05) { ok = false; break; }
      pts.Add(pr.XYZPoint);
    }
    if (!ok) continue;
    var us = pts.Select(pu).ToList(); var vs = pts.Select(pv).ToList();
    if (alongV) { // pipes run up/down: labels on one side, rows top-down in system order, straight leaders
      var order = Enumerable.Range(0, n).OrderBy(j => sysRank(grp[j])).ThenBy(j => sys[grp[j]], StringComparer.Ordinal).ToList();
      var mids = new List<double> { pv(pa) }; double away = 0; bool nearT = nearSet.Contains(tq) && chgA.Count > 0;
      if (nearT) { // next to a size change: the nearest row at pa, the other rows grow away from the change
        var cp = chgA.OrderBy(q => plan(q, pa)).First(); away = Math.Sign(pv(pa) - pv(cp)); if (away == 0) away = 1;
        mids[0] = pv(pa) + away * (n - 1) / 2.0 * step;
      }
      if (wide && pastEnds) { // short pipes between other pipes: stack beyond the pipe ends, bent leaders reach back
        double vlo = grp.Min(id => Math.Min(pv(crv[id].GetEndPoint(0)), pv(crv[id].GetEndPoint(1))));
        double vhi = grp.Max(id => Math.Max(pv(crv[id].GetEndPoint(0)), pv(crv[id].GetEndPoint(1))));
        double half = (n - 1) / 2.0 * step + hh + g + 0.5 * k;
        for (int sh = 0; sh < 3; sh++) { mids.Add(vhi + half + sh * step); mids.Add(vlo - half - sh * step); }
      }
      for (int mi = 0; mi < mids.Count; mi++) {
      double mid0 = mids[mi];
      // beside a size change rows stay in system order; if that puts the host's leader too far from the change, slide the stack so the host's row sits at the near spot
      double hostMid = pv(pa) - ((n - 1) / 2.0 - order.IndexOf(0)) * step;
      foreach (var mid in mi == 0 && nearT && n > 1 ? new[] { mid0, hostMid } : new[] { mid0 })
      // beyond the pipe ends the rows must follow the pipes (no crossing leaders): try first the side where that is also system order
      foreach (var s in new[] { 1, -1 }.OrderBy(sx => mi == 0 || Enumerable.Range(0, n).OrderBy(j => (mid > vs[j] ? 1 : -1) * sx * us[j]).SequenceEqual(order) ? 0 : 1).ToArray())
      foreach (var ld in LDS) {
        double outerU = s > 0 ? us.Max() : us.Min(), hu = outerU + s * (ld * k + hw);
        // rows: beside the pipes -> system order; beyond the pipe ends -> the pipe nearest the text takes the nearest row (no crossings)
        var ord = mi == 0 ? order : Enumerable.Range(0, n).OrderBy(j => (mid > vs[j] ? 1 : -1) * s * us[j]).ToList();
        if (strictOrder && !ord.SequenceEqual(order)) continue;
        var rows = new double[n]; for (int r = 0; r < n; r++) rows[ord[r]] = mid + ((n - 1) / 2.0 - r) * step;
        var ve = Enumerable.Range(0, n).Select(j => clampV(grp[j], rows[j])).ToArray(); // leader end on each pipe
        if (!pastEnds && Enumerable.Range(0, n).Any(j => Math.Abs(ve[j] - rows[j]) > 1e-6)) continue; // every row beside its own pipe: straight leaders that stay off the joint
        if (nearT && Enumerable.Range(0, n).Min(j => zoneChg[find(grp[j])].Select(q => plan(q, at(us[j], ve[j], pts[j]))).DefaultIfEmpty(1e9).Min()) * ft > NEAR_CHANGE_MM.Max() + 20) continue; // the nearest row of the stack within 500 mm of its change
        var rect = new[] { hu - hw - g, mid - (n - 1) / 2.0 * step - hh - g, hu + hw + g, mid + (n - 1) / 2.0 * step + hh + g };
        var lead = new List<double[]>(); // square leaders: along the pipe to the row, then across into the text
        for (int j = 0; j < n; j++) {
          if (Math.Abs(ve[j] - rows[j]) > 1e-6) lead.Add(new[] { us[j], ve[j], us[j], rows[j] });
          lead.Add(new[] { us[j], rows[j], hu - s * hw, rows[j] });
        }
        if (!free(rect) || !leadersFree(lead)) continue;
        if (lead.Any(L => L[0] == L[2] && lead.Any(M => M[1] == M[3] && M != L && segHit(new[] { L[0] - 1e-4, Math.Min(L[1], L[3]), L[0] + 1e-4, Math.Max(L[1], L[3]) }, M) && Math.Abs(M[1] - L[3]) > 1e-6))) continue; // leaders cross
        for (int j = 0; j < n; j++) {
          bool bent = Math.Abs(ve[j] - rows[j]) > 1e-6;
          mk(grp[j], at(us[j], ve[j], pts[j]), at(hu, rows[j], pts[j]), bent ? at(us[j], rows[j], pts[j]) : null);
        }
        commit(rect, lead); return true;
      }
      }
    } else { // pipes run across: rows stacked above/below in system order; the leader of the row nearest the pipes is nearest the text, so leaders never cross
      double cu = pu(pa);
      foreach (var sh in SHS) foreach (var sv in new[] { 1, -1 }) foreach (var su in new[] { 1, -1 }) {
        var topDown = Enumerable.Range(0, n).OrderBy(j => sysRank(grp[j])).ThenBy(j => sys[grp[j]], StringComparer.Ordinal).ToList();
        var order = sv < 0 ? topDown : Enumerable.Reverse(topDown).ToList(); // order[r] = row r counted out from the pipes
        double near = (sv > 0 ? vs.Max() : vs.Min()) + sv * sh * k;
        double textStart = cu + su * (1.2 * (n - 1) + 1.5) * k, hu = textStart + su * hw;
        var rows = new double[n]; var lu = new double[n];
        for (int r = 0; r < n; r++) { rows[order[r]] = near + sv * r * step; lu[order[r]] = cu + su * 1.2 * (n - 1 - r) * k; }
        // every leader must start on its own pipe piece: past the end Revit pulls it slanted to the pipe end
        if (!alongOk && Enumerable.Range(0, n).Any(j => { double a0 = pu(crv[grp[j]].GetEndPoint(0)), a1 = pu(crv[grp[j]].GetEndPoint(1));
          return lu[j] < Math.Min(a0, a1) + 0.05 || lu[j] > Math.Max(a0, a1) - 0.05; })) continue;
        var rect = new[] { hu - hw - g, Math.Min(near, near + sv * (n - 1) * step) - hh - g, hu + hw + g, Math.Max(near, near + sv * (n - 1) * step) + hh + g };
        var lead = new List<double[]>();
        for (int j = 0; j < n; j++) { lead.Add(new[] { lu[j], vs[j], lu[j], rows[j] }); lead.Add(new[] { lu[j], rows[j], textStart, rows[j] }); }
        if (!free(rect) || !leadersFree(lead)) continue;
        for (int j = 0; j < n; j++) mk(grp[j], at(lu[j], vs[j], pts[j]), at(hu, rows[j], pts[j]), at(lu[j], rows[j], pts[j]));
        commit(rect, lead); return true;
      }
    }
  }
  return false;
};
// every position with the rows in system order (e.g. VF above VR) is tried before any position that needs another order
Func<List<long>, bool> tryGroup = grp => tryGroupAt(grp, true) || tryGroupAt(grp, false);

// --- which zones need a tag ---
var eligible = new List<long>(); int nShort = 0, nDone = 0;
foreach (var z in zones) {
  if (z.Value.Any(i => taggedPipes.Contains(i))) { nDone++; continue; }
  var hz = z.Value.Where(i => horiz.Contains(i)).ToList();
  if (!hz.Any(i => crv[i].Length * ft >= MIN_HOST_MM) || hz.Sum(i => crv[i].Length) * ft < (z.Value.Any(i => sameSizeBranch.Contains(i)) ? Math.Max(MIN_ZONE_MM, BRANCH_MIN_MM) : MIN_ZONE_MM)) { nShort++; continue; }
  eligible.Add(z.Key);
}
var eligibleSet = new HashSet<long>(eligible);
var doneZones = new HashSet<long>();
var stacked = new HashSet<long>(); // pipes that already carry a label from this run
Func<long, List<long>> partnersOf = host => { // nearest parallel pipe per other system, zones that still need a tag
  var mid = crv[host].Evaluate(0.5, true); var da = dir2(host); var best = new Dictionary<string, long>(); var bd = new Dictionary<string, double>();
  var nearAlong = nearTs(host).Select(t => t * crv[host].Length).ToList();   // positions 100-500 mm from the size change
  double margin = 30 / ft;
  foreach (var q in horiz) {
    if (q == host || sys[q] == sys[host] || crv[q].Length * ft < PARTNER_MIN_MM) continue;
    long zq = find(q); if (zq == find(host) || taggedPipes.Contains(q) || stacked.Contains(q)) continue;
    if (!STACK_SAME_SIZE && (!eligibleSet.Contains(zq) || doneZones.Contains(zq))) continue;
    var db = dir2(q); if (Math.Abs(da.X * db.Y - da.Y * db.X) > 0.02) continue;
    var w = crv[q].GetEndPoint(0) - mid; double perp = Math.Abs(w.X * da.Y - w.Y * da.X); if (perp >= PAIR_MM / ft) continue;
    var h0 = crv[host].GetEndPoint(0); double hl = crv[host].Length; // q must run beside the host for >= PARTNER_MIN_MM
    double qa = (crv[q].GetEndPoint(0) - h0).X * da.X + (crv[q].GetEndPoint(0) - h0).Y * da.Y, qb = (crv[q].GetEndPoint(1) - h0).X * da.X + (crv[q].GetEndPoint(1) - h0).Y * da.Y;
    if (Math.Min(hl, Math.Max(qa, qb)) - Math.Max(0, Math.Min(qa, qb)) < PARTNER_MIN_MM / ft) continue;
    // a partner that runs beside a near-change position beats a closer one that does not (stack can sit near the change)
    bool coversNear = nearAlong.Any(s => s >= Math.Min(qa, qb) + margin && s <= Math.Max(qa, qb) - margin);
    double score = perp + (nearAlong.Count > 0 && !coversNear ? 1000 : 0);
    if (!bd.ContainsKey(sys[q]) || score < bd[sys[q]]) { bd[sys[q]] = score; best[sys[q]] = q; }
  }
  return best.Keys.OrderBy(x => bd[x]).Take(MAX_STACK - 1).Select(x => best[x]).ToList();
};

// --- hide the links while tagging: with large links showing, every regeneration costs ~20 s ---
// The walls etc. to avoid were read above. The template is taken off meanwhile (it controls the links); both are put back at the end.
var linkCat = new ElementId(BuiltInCategory.OST_RvtLinks); var tpl0 = view.ViewTemplateId;
if (tpl0 != ElementId.InvalidElementId) view.ViewTemplateId = ElementId.InvalidElementId;
bool hidLinks = view.CanCategoryBeHidden(linkCat) && !view.GetCategoryHidden(linkCat);
if (hidLinks) view.SetCategoryHidden(linkCat, true);

// --- place ---
double tSetup = secs();
int queueStacked = 0, nTagged = 0, nLeft = 0, nPairs = 0; var noSpace = new List<string>(); var skippedMain = new List<string>();
var retry = new List<long>(); double hostMin = MIN_HOST_MM; var usedHosts = new HashSet<long>();
Action<long, bool> place = (zr, last) => {
  var hz = zones[zr].Where(i => horiz.Contains(i) && crv[i].Length * ft >= hostMin).ToList();
  // hosts nearest to the size change first, then the longest
  Func<long, double> chgDist = i => { var chg = zoneChg[zr]; if (chg.Count == 0) return 0;
    return Math.Round(Math.Min(chg.Min(q => plan(q, crv[i].GetEndPoint(0))), chg.Min(q => plan(q, crv[i].GetEndPoint(1)))) * ft / 100); };
  var hosts = hz.OrderByDescending(i => nearTs(i).Count > 0 ? 1 : 0).ThenBy(chgDist).ThenByDescending(i => crv[i].Length).Take(4).ToList();
  if (hosts.Count == 0) { doneZones.Add(zr); return; }
  bool placed = false;
  bool main = MAIN_FROM_MM > 0 && hosts.Max(i => odMm(i)) >= MAIN_FROM_MM;
  // retry pass, tiers { near the change only, text may cross the links, stacks (else lone tags), past the pipe ends, long shoulders }:
  // a stack anywhere beside the pipe is cleaner than two lone tags, so all stack tiers come first; a tag far above or below
  // a horizontal pipe (long shoulder) comes after a spot further along the branch with a short leader
  var tiers = new List<bool[]>();
  if (!wide) tiers.Add(new[] { false, false, true, false, false });
  else foreach (var st in new[] { true, false }) foreach (var lg in new[] { false, true }) foreach (var nr in new[] { true, false })
    foreach (var ov in TEXT_OVER_LINKS ? new[] { false, true } : new[] { false }) tiers.Add(new[] { nr, ov, st, false, lg });
  if (wide && PAST_ENDS) tiers.Add(new[] { false, TEXT_OVER_LINKS, true, true, true });
  foreach (var along in wide ? new[] { false, true } : new[] { false }) {
  alongOk = along;
  foreach (var tier in tiers) {
  bool no = tier[0]; nearOnly = no; overLinks = tier[1]; pastEnds = tier[3]; SHS = tier[4] ? new[] { SHOULDER_MM, SHOULDER_MM + 4, SHOULDER_MM + 8 } : new[] { SHOULDER_MM };
  bool anyNear = hosts.Any(i => nearTs(i).Count > 0);
  foreach (var host in hosts) {
    if (anyNear && (!wide || no) && nearTs(host).Count == 0) continue; // a host at the change waits for the retry rather than a far host taking the zone
    var mates = PAIRS ? partnersOf(host) : new List<long>();
    while (mates.Count > 0 && nTagged + 1 + mates.Count > MAX_TAGS) mates.RemoveAt(mates.Count - 1);
    bool grouped = false;
    for (int m = mates.Count; m >= 1 && !grouped && tier[2]; m--) { // try the full stack, then smaller
      var grp = new List<long> { host }; grp.AddRange(mates.Take(m));
      if (tryGroup(grp)) { foreach (var q in grp) { doneZones.Add(find(q)); stacked.Add(q); } nTagged += grp.Count; queueStacked += grp.Count; nPairs++; grouped = true; }
    }
    if (grouped) { placed = true; usedHosts.Add(host); break; }
    if (!main && (wide ? !tier[2] : last || mates.Count == 0) && trySingle(host)) { stacked.Add(host); nTagged++; placed = true; usedHosts.Add(host); break; } // with partners: a lone tag only after the stack retry failed
  }
  if (placed) break;
  }
  if (placed) break;
  }
  nearOnly = false; overLinks = false; pastEnds = false; alongOk = false;
  if (placed || last) doneZones.Add(zr);
  if (!placed) { if (last) (main ? skippedMain : noSpace).Add(label(hosts[0]) + " (" + hosts[0] + ")"); else retry.Add(zr); }
};
foreach (var zr in eligible) {
  if (doneZones.Contains(zr)) continue;
  if (nTagged >= MAX_TAGS - 1 || secs() > TIME_LIMIT_S) { nLeft++; continue; }
  place(zr, !RETRY);
}
if (RETRY) { // second try: every 10 % along the pipe, longer leaders, shorter host pipes
  ts = new[] { 0.5, 0.4, 0.6, 0.3, 0.7, 0.2, 0.8, 0.1, 0.9 }; LDS = new[] { LEADER_MM, LEADER_MM + 4, LEADER_MM + 8 };
  hostMin = PARTNER_MIN_MM; wide = true;
  foreach (var zr in retry) {
    if (doneZones.Contains(zr)) continue;
    if (nTagged >= MAX_TAGS - 1 || secs() > TIME_LIMIT_S) { nLeft++; continue; }
    place(zr, true);
  }
}
double tPlaced = secs();
if (oldTags.Count > 0) document.Delete(oldTags); // here, while the links are hidden: with links visible it is minutes instead of seconds
makeTags();
if (hidLinks) view.SetCategoryHidden(linkCat, false);
if (tpl0 != ElementId.InvalidElementId) view.ViewTemplateId = tpl0; // read nothing from the view after this: it regenerates with the links
var sb = new System.Text.StringBuilder();
sb.AppendLine("View: " + view.Name + " 1:" + view.Scale + " | tag: " + tagType.FamilyName);
sb.AppendLine(linkReport);
sb.AppendLine("Size zones: " + zones.Count + " | tags now: " + nTagged + " (" + nPairs + " stacks) | old tags replaced: " + oldTags.Count + " | already tagged: " + nDone + " | too short: " + nShort + " | labels over linked elements: " + nOver + " | pipes labelled twice: " + made.GroupBy(m => m.Item1).Count(x => x.Count() > 1) + " | no free space: " + noSpace.Count + " | left: " + nLeft + (nLeft > 0 ? " -> run again" : ""));
if (skippedMain.Count > 0) sb.AppendLine("  main pipes skipped (no room for a supply/return stack): " + string.Join(", ", skippedMain));
sb.AppendLine("  zones labelled more than once: " + made.GroupBy(m => find(m.Item1)).Count(x => x.Count() > 1) + " | lone tags: " + (nTagged - queueStacked) );
foreach (var s in noSpace.Take(25)) sb.AppendLine("  no space: " + s);
int dNear = 0, dFar = 0, dNone = 0; var farList = new List<string>(); // distance from each tag's leader point to its zone's nearest size change
foreach (var mt in made.Where(m => usedHosts.Contains(m.Item1))) { var chg = zoneChg[find(mt.Item1)]; if (chg.Count == 0) { dNone++; continue; }
  double dmm = chg.Min(q => plan(q, mt.Item2)) * ft; if (dmm <= 520) dNear++; else { dFar++; farList.Add(label(mt.Item1) + " " + Math.Round(dmm) + " mm"); } }
sb.AppendLine("host tag distance from its size change: 100-500 mm: " + dNear + " | further: " + dFar + (farList.Count > 0 ? " (" + string.Join(", ", farList.Take(15)) + ")" : "") + " | zone has no size change: " + dNone);
sb.AppendLine("time: setup " + tSetup.ToString("0.0") + " s, positions found at " + tPlaced.ToString("0.0") + " s, total " + secs().ToString("0.0") + " s");
return sb.ToString();
