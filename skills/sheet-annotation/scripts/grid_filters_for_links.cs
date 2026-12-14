// grid_filters_for_links.cs - after models are linked: hide the linked models' grids and show the model's own grids
// halftone, with two view filters (on the view template if the view has one, so every view of that template gets it).
// Run with send_code_to_revit, mode modify. Safe to run again: existing filters of the same names are updated.
// Own grids are matched by their IFC GUID (every grid has a unique one, linked grids never share it), so the rule
// works whatever the links' grid types are. Run it again after adding grids to the model.
// Fallback when own grids have no IFC GUID: match by grid type name (fails if a link uses the same type name).
// ===== INPUTS =====
string VIEW_NAME = "";                          // plan view whose template (or the view itself) gets the filters ("" = active view)
string HIDE_FILTER = "Grids - linked (off)";   // filter name: every grid that is not the model's own -> hidden
string HALF_FILTER = "Grids - halftone";       // filter name: the model's own grids -> halftone ("" = leave own grids as they are)
// ==================
var view = string.IsNullOrEmpty(VIEW_NAME) ? document.ActiveView
  : new FilteredElementCollector(document).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == VIEW_NAME);
if (view == null) return "STOP: view '" + VIEW_NAME + "' not found";
var target = (document.GetElement(view.ViewTemplateId) as View) ?? view;
var grids = new FilteredElementCollector(document).OfClass(typeof(Grid)).Cast<Grid>().ToList();
if (grids.Count == 0) return "STOP: the model has no grids of its own";
var cats = new List<ElementId> { new ElementId(BuiltInCategory.OST_Grids) };

ElementFilter isOwn, notOwn; string how;
var guids = grids.Select(g => g.get_Parameter(BuiltInParameter.IFC_GUID)?.AsString()).ToList();
if (guids.All(s => !string.IsNullOrEmpty(s))) {
  var pid = new ElementId(BuiltInParameter.IFC_GUID);
  isOwn = new LogicalOrFilter(guids.Select(s => (ElementFilter)new ElementParameterFilter(ParameterFilterRuleFactory.CreateEqualsRule(pid, s))).ToList());
  notOwn = new LogicalAndFilter(guids.Select(s => (ElementFilter)new ElementParameterFilter(ParameterFilterRuleFactory.CreateNotEqualsRule(pid, s))).ToList());
  how = "IFC GUID of the " + grids.Count + " own grids";
} else {
  var types = grids.Select(g => document.GetElement(g.GetTypeId())?.Name).Distinct().ToList();
  if (types.Count != 1) return "STOP: own grids have no IFC GUID and use " + types.Count + " types - set the rule by hand";
  var pid = new ElementId(BuiltInParameter.ALL_MODEL_TYPE_NAME);
  isOwn = new ElementParameterFilter(ParameterFilterRuleFactory.CreateEqualsRule(pid, types[0]));
  notOwn = new ElementParameterFilter(ParameterFilterRuleFactory.CreateNotEqualsRule(pid, types[0]));
  how = "grid type '" + types[0] + "' (check that no link uses the same type name)";
}
Func<string, ElementFilter, ParameterFilterElement> getOrMake = (name, f) => {
  var ex = new FilteredElementCollector(document).OfClass(typeof(ParameterFilterElement)).Cast<ParameterFilterElement>().FirstOrDefault(x => x.Name == name);
  if (ex != null) { ex.SetCategories(cats); ex.SetElementFilter(f); return ex; }
  return ParameterFilterElement.Create(document, name, cats, f); };
var fOff = getOrMake(HIDE_FILTER, notOwn);
if (!target.GetFilters().Contains(fOff.Id)) target.AddFilter(fOff.Id);
target.SetFilterVisibility(fOff.Id, false);
if (!string.IsNullOrEmpty(HALF_FILTER)) {
  var fHalf = getOrMake(HALF_FILTER, isOwn);
  if (!target.GetFilters().Contains(fHalf.Id)) target.AddFilter(fHalf.Id);
  target.SetFilterVisibility(fHalf.Id, true);
  target.SetFilterOverrides(fHalf.Id, new OverrideGraphicSettings().SetHalftone(true));
}
string warn = target.IsTemplate && target.GetNonControlledTemplateParameterIds().Contains(new ElementId(BuiltInParameter.VIS_GRAPHICS_FILTERS))
  ? " | WARNING: the template does not control V/G filters, so its views ignore them" : "";
int nViews = target.IsTemplate ? new FilteredElementCollector(document).OfClass(typeof(View)).Cast<View>().Count(v => !v.IsTemplate && v.ViewTemplateId == target.Id) : 1;
return "own grids matched by " + how + " | filters on " + (target.IsTemplate ? "template '" + target.Name + "' (" + nViews + " views)" : "view '" + target.Name + "'")
  + ": '" + HIDE_FILTER + "' hidden" + (string.IsNullOrEmpty(HALF_FILTER) ? "" : ", '" + HALF_FILTER + "' halftone") + warn;
