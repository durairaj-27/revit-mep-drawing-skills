// check_tags_image.cs - export a plan view to PNG so the agent can LOOK at the tags after placing them.
// Run with send_code_to_revit, mode modify, transactionMode none (exports are not model changes).
// The bridge only allows exports into %LOCALAPPDATA%\COWI\RevitMCP\exports (adapt for other bridges).
// Then crop the PNG into 3-4 tiles (e.g. with Pillow) and read each tile: look for text on text,
// leaders through text, text on grid bubbles. Fix the inputs of tag_pipes.cs (CHAR_MM, TEXT_H_MM) if
// the real text is bigger than estimated: measure a tag's text width in pixels against two gridlines
// whose distance you know (paper mm = model mm / scale).
// ===== INPUTS =====
string VIEW_NAME = "";   // view to export ("" = active view)
string FILE_NAME = "tag_check";
int PIXELS = 8000;   // wide views need many pixels so 2.5 mm text stays readable
// ==================
var view = string.IsNullOrEmpty(VIEW_NAME) ? document.ActiveView : new FilteredElementCollector(document).OfClass(typeof(View)).Cast<View>().FirstOrDefault(x => !x.IsTemplate && x.Name == VIEW_NAME);
if (view == null) return "STOP: view '" + VIEW_NAME + "' not found";
var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "COWI", "RevitMCP", "exports");
var opt = new ImageExportOptions {
  ExportRange = ExportRange.SetOfViews, FilePath = System.IO.Path.Combine(dir, FILE_NAME),
  ZoomType = ZoomFitType.FitToPage, PixelSize = PIXELS, ImageResolution = ImageResolution.DPI_300,
  HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG, FitDirection = FitDirectionType.Horizontal };
opt.SetViewsAndSheets(new List<ElementId> { view.Id });
document.ExportImage(opt);
return string.Join("\n", System.IO.Directory.GetFiles(dir, FILE_NAME + "*"));
