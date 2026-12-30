using System;
using System.Collections.Generic;
using SD = System.Drawing;
using Rhino;
using Rhino.Display;
using RG = Rhino.Geometry;

namespace BlenderCompass
{
    internal sealed class ProjectedAxis
    {
        public string Name { get; set; }
        public RG.Vector3d Vec { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Depth { get; set; }
        public SD.Color Color { get; set; }
        public bool IsPos { get; set; }
    }

    internal struct CompassButtonRects
    {
        public SD.Rectangle Prev;
        public SD.Rectangle Next;
        public SD.Rectangle Home;
        public SD.Rectangle SaveCp;
        public SD.Rectangle Plane;
        public SD.Rectangle Proj;
        public SD.Rectangle ViewCp;
        public SD.Rectangle Flip;
        public SD.Rectangle AutoCp;
        public SD.Rectangle Scale;
    }

    internal sealed class CPlaneCompassConduit : DisplayConduit
    {
        public double Radius { get; set; } = 42.0;
        public double MarginRight { get; set; } = 76.0;
        public double MarginTop { get; set; } = 74.0;

        // True: active CPlane | False: WorldXY plane
        public bool UseCPlane { get; set; } = true;

        // True: automatically align CPlane to the view when clicking an axis
        public bool AutoAlignCPlane { get; set; } = true;

        // Per-viewport remembered custom CPlanes and CPlane history stacks
        public Dictionary<Guid, RG.Plane> SavedCPlanes { get; } = new Dictionary<Guid, RG.Plane>();
        public Dictionary<Guid, List<RG.Plane>> CpHistory { get; } = new Dictionary<Guid, List<RG.Plane>>();
        public Dictionary<Guid, int> CpIndex { get; } = new Dictionary<Guid, int>();

        // Display modes whose View Scaling was modified by this conduit (restored on shutdown)
        public HashSet<Guid> ModifiedDisplayModes { get; } = new HashSet<Guid>();

        // Per-display-mode last custom non-proportional view scale for quick toggle
        public Dictionary<Guid, (double ScaleX, double ScaleY)> LastCustomViewScales { get; }
            = new Dictionary<Guid, (double ScaleX, double ScaleY)>();

        public static (double Sx, double Sy) GetDisplayModeScale(RhinoViewport viewport)
        {
            DisplayModeDescription mode = viewport?.DisplayMode != null
                ? DisplayModeDescription.GetDisplayMode(viewport.DisplayMode.Id)
                : null;
            if (mode?.DisplayAttributes?.ViewSpecificAttributes != null)
            {
                double sx = mode.DisplayAttributes.ViewSpecificAttributes.HorizontalViewportScale;
                double sy = mode.DisplayAttributes.ViewSpecificAttributes.VerticalViewportScale;
                return (sx > 0.0 ? sx : 1.0, sy > 0.0 ? sy : 1.0);
            }

            return (1.0, 1.0);
        }

        public static bool IsDisplayModeScaled(RhinoViewport viewport)
        {
            (double sx, double sy) = GetDisplayModeScale(viewport);
            return Math.Abs(sx - 1.0) > 1e-3 || Math.Abs(sy - 1.0) > 1e-3;
        }

        public bool SetDisplayModeScale(RhinoViewport viewport, double sx, double sy)
        {
            DisplayModeDescription mode = viewport?.DisplayMode != null
                ? DisplayModeDescription.GetDisplayMode(viewport.DisplayMode.Id)
                : null;
            if (mode?.DisplayAttributes?.ViewSpecificAttributes == null)
                return false;

            double curSx = mode.DisplayAttributes.ViewSpecificAttributes.HorizontalViewportScale;
            double curSy = mode.DisplayAttributes.ViewSpecificAttributes.VerticalViewportScale;
            if (Math.Abs(curSx - sx) <= 1e-3 && Math.Abs(curSy - sy) <= 1e-3)
                return false;

            mode.DisplayAttributes.ViewSpecificAttributes.HorizontalViewportScale = sx;
            mode.DisplayAttributes.ViewSpecificAttributes.VerticalViewportScale = sy;
            DisplayModeDescription.UpdateDisplayMode(mode);

            if (Math.Abs(sx - 1.0) > 1e-3 || Math.Abs(sy - 1.0) > 1e-3)
                ModifiedDisplayModes.Add(mode.Id);
            else
                ModifiedDisplayModes.Remove(mode.Id);

            return true;
        }

        public void RestoreAllModifiedDisplayModes()
        {
            if (ModifiedDisplayModes.Count == 0)
                return;

            List<Guid> modeIds = new List<Guid>(ModifiedDisplayModes);
            foreach (Guid modeId in modeIds)
            {
                DisplayModeDescription mode = DisplayModeDescription.GetDisplayMode(modeId);
                if (mode?.DisplayAttributes?.ViewSpecificAttributes != null)
                {
                    mode.DisplayAttributes.ViewSpecificAttributes.HorizontalViewportScale = 1.0;
                    mode.DisplayAttributes.ViewSpecificAttributes.VerticalViewportScale = 1.0;
                    DisplayModeDescription.UpdateDisplayMode(mode);
                }
            }

            ModifiedDisplayModes.Clear();
        }

        // Hover state for visual feedback
        public string HoverAxis { get; set; }
        public string HoverBtn { get; set; }
        public bool IsHovered { get; set; }

        private bool _errPrinted;

        public static bool PlanesEqual(RG.Plane p1, RG.Plane p2, double tol = 1e-4)
        {
            if (!p1.IsValid || !p2.IsValid)
                return false;

            return p1.Origin.DistanceTo(p2.Origin) < tol
                && (p1.XAxis * p2.XAxis) > 0.9999
                && (p1.YAxis * p2.YAxis) > 0.9999;
        }

        private static bool IsCardinalAxis(RG.Vector3d v)
        {
            return Math.Abs(v * RG.Vector3d.XAxis) > 0.9999
                || Math.Abs(v * RG.Vector3d.YAxis) > 0.9999
                || Math.Abs(v * RG.Vector3d.ZAxis) > 0.9999;
        }

        public static bool IsWorldStandardPlane(RG.Plane plane, double tol = 1e-4)
        {
            return plane.IsValid
                && plane.Origin.DistanceTo(RG.Point3d.Origin) < tol
                && IsCardinalAxis(plane.XAxis)
                && IsCardinalAxis(plane.YAxis);
        }

        public void ActivateCPlaneMode(RhinoViewport viewport)
        {
            if (viewport == null)
                return;

            RG.Plane curCp = viewport.ConstructionPlane();
            UseCPlane = true;
            SavedCPlanes[viewport.Id] = curCp;
            SyncCPlaneHistory(viewport);
        }

        public (double Cx, double Cy) GetCenter(RhinoViewport viewport)
        {
            int w = viewport.Size.Width;
            return (w - MarginRight, MarginTop);
        }

        public RG.Plane GetActivePlane(RhinoViewport viewport)
        {
            return UseCPlane ? viewport.ConstructionPlane() : RG.Plane.WorldXY;
        }

        /// <summary>
        /// Tracks viewport CPlane changes and maintains a history stack of up to 10 entries.
        /// </summary>
        public void SyncCPlaneHistory(RhinoViewport viewport)
        {
            Guid vpId = viewport.Id;
            RG.Plane curCp = viewport.ConstructionPlane();

            if (!CpHistory.TryGetValue(vpId, out List<RG.Plane> hist))
            {
                CpHistory[vpId] = new List<RG.Plane> { curCp };
                CpIndex[vpId] = 0;
                return;
            }

            int idx = CpIndex[vpId];
            if (!PlanesEqual(hist[idx], curCp))
            {
                if (idx + 1 < hist.Count)
                    hist.RemoveRange(idx + 1, hist.Count - (idx + 1));

                hist.Add(curCp);
                if (hist.Count > 10)
                    hist.RemoveAt(0);

                CpIndex[vpId] = hist.Count - 1;

                // Automatically enter CPlane mode when an external action (e.g. AutoCPlane or panel) sets a non-world CPlane.
                if (!UseCPlane && !IsWorldStandardPlane(curCp))
                {
                    UseCPlane = true;
                    SavedCPlanes[vpId] = curCp;
                }
            }
        }

        /// <summary>
        /// Returns whether previous and next CPlane history entries are available.
        /// </summary>
        public (bool CanPrev, bool CanNext) GetHistoryState(RhinoViewport viewport)
        {
            Guid vpId = viewport.Id;
            if (!CpHistory.TryGetValue(vpId, out List<RG.Plane> hist))
                return (false, false);

            int idx = CpIndex[vpId];
            return (idx > 0, idx < hist.Count - 1);
        }

        /// <summary>
        /// Computes 2D screen rectangles for all compass control buttons.
        /// </summary>
        public CompassButtonRects GetButtonRects(RhinoViewport viewport)
        {
            (double cx, double cy) = GetCenter(viewport);

            // Top left/right: previous / next CPlane history arrows
            const int iconSize = 20;
            int topY = (int)(cy - Radius - 14.0);
            SD.Rectangle rectPrev = new SD.Rectangle((int)(cx - Radius - 14.0), topY, iconSize, iconSize);
            SD.Rectangle rectNext = new SD.Rectangle((int)(cx + Radius - 6.0), topY, iconSize, iconSize);

            // Bottom left of compass: Home (World Perspective view)
            // Bottom right of compass: Save current CPlane (left-click) / NamedCPlane panel (right-click)
            int homeY = (int)(cy + Radius - 6.0);
            SD.Rectangle rectHome = new SD.Rectangle(rectPrev.X, homeY, iconSize, iconSize);
            SD.Rectangle rectSaveCp = new SD.Rectangle(rectNext.X, homeY, iconSize, iconSize);

            // Row 1: CPlane/World toggle and Perspective/Parallel toggle
            int btnY1 = (int)(cy + Radius + 18.0);
            const int btnW = 50;
            const int btnH = 20;
            const int gap = 6;
            int fullW = btnW * 2 + gap;
            SD.Rectangle rectPlane = new SD.Rectangle((int)(cx - btnW - gap / 2.0), btnY1, btnW, btnH);
            SD.Rectangle rectProj = new SD.Rectangle((int)(cx + gap / 2.0), btnY1, btnW, btnH);

            // Row 2: Create CPlane from current view
            int btnY2 = btnY1 + btnH + 5;
            SD.Rectangle rectViewCp = new SD.Rectangle(rectPlane.X, btnY2, fullW, btnH);

            // Row 3: Flip view (left-click horizontal / right-click vertical)
            int btnY3 = btnY2 + btnH + 5;
            SD.Rectangle rectFlip = new SD.Rectangle(rectPlane.X, btnY3, fullW, btnH);

            // Row 4: Auto-align CPlane switch
            int btnY4 = btnY3 + btnH + 5;
            SD.Rectangle rectAutoCp = new SD.Rectangle(rectPlane.X, btnY4, fullW, btnH);

            // Row 5: Non-proportional view scaling (Display Mode View Scaling)
            int btnY5 = btnY4 + btnH + 5;
            SD.Rectangle rectScale = new SD.Rectangle(rectPlane.X, btnY5, fullW, btnH);

            return new CompassButtonRects
            {
                Prev = rectPrev,
                Next = rectNext,
                Home = rectHome,
                SaveCp = rectSaveCp,
                Plane = rectPlane,
                Proj = rectProj,
                ViewCp = rectViewCp,
                Flip = rectFlip,
                AutoCp = rectAutoCp,
                Scale = rectScale
            };
        }

        public (List<ProjectedAxis> Axes, double Cx, double Cy) GetProjectedAxes(RhinoViewport viewport)
        {
            RG.Plane plane = GetActivePlane(viewport);
            RG.Vector3d camX = viewport.CameraX;
            RG.Vector3d camY = viewport.CameraY;
            RG.Vector3d camZ = viewport.CameraZ;
            (double cx, double cy) = GetCenter(viewport);

            (string Name, RG.Vector3d Vec, SD.Color Color, bool IsPos)[] axesDef =
            {
                ("X",  plane.XAxis,  SD.Color.FromArgb(235, 75, 75),   true),
                ("Y",  plane.YAxis,  SD.Color.FromArgb(85, 205, 85),   true),
                ("Z",  plane.ZAxis,  SD.Color.FromArgb(75, 145, 245),  true),
                ("-X", -plane.XAxis, SD.Color.FromArgb(150, 60, 60),   false),
                ("-Y", -plane.YAxis, SD.Color.FromArgb(60, 130, 60),   false),
                ("-Z", -plane.ZAxis, SD.Color.FromArgb(60, 95, 155),   false),
            };

            List<ProjectedAxis> projected = new List<ProjectedAxis>(6);
            foreach (var def in axesDef)
            {
                double px = cx + (def.Vec * camX) * Radius;
                double py = cy - (def.Vec * camY) * Radius;
                double depth = def.Vec * camZ;

                projected.Add(new ProjectedAxis
                {
                    Name = def.Name,
                    Vec = def.Vec,
                    X = px,
                    Y = py,
                    Depth = depth,
                    Color = def.Color,
                    IsPos = def.IsPos
                });
            }

            projected.Sort((a, b) => a.Depth.CompareTo(b.Depth));
            return (projected, cx, cy);
        }

        private static void Draw2dCircle(DisplayPipeline display, double cx, double cy, double r, SD.Color color, double thickness = 1.5, int segments = 32)
        {
            SD.Point[] pts = new SD.Point[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                double ang = 2.0 * Math.PI * i / segments;
                pts[i] = new SD.Point((int)(cx + r * Math.Cos(ang)), (int)(cy + r * Math.Sin(ang)));
            }

            for (int i = 0; i < segments; i++)
            {
                display.Draw2dLine(pts[i], pts[i + 1], color, (float)thickness);
            }
        }

        private static void DrawButton(DisplayPipeline display, SD.Rectangle rect, string text, bool isHover, SD.Color accentColor, bool isActive = false)
        {
            SD.Color fillCol;
            SD.Color strokeCol;
            SD.Color textCol;

            if (isActive)
            {
                fillCol = isHover ? SD.Color.FromArgb(205, 50, 120, 190) : SD.Color.FromArgb(165, 35, 95, 155);
                strokeCol = isHover ? SD.Color.White : accentColor;
                textCol = SD.Color.White;
            }
            else
            {
                fillCol = isHover ? SD.Color.FromArgb(170, 65, 65, 70) : SD.Color.FromArgb(110, 35, 35, 38);
                strokeCol = isHover ? SD.Color.White : accentColor;
                textCol = strokeCol;
            }

            display.Draw2dRectangle(rect, strokeCol, 1, fillCol);
            RG.Point2d textPt = new RG.Point2d(rect.X + rect.Width / 2.0, rect.Y + rect.Height / 2.0);
            display.Draw2dText(text, textCol, textPt, true, 10, "Arial");
        }

        private static void DrawArrowIcon(DisplayPipeline display, SD.Rectangle rect, string direction, bool enabled, bool isHover)
        {
            SD.Color fillCol;
            SD.Color strokeCol;
            SD.Color arrowCol;

            if (!enabled)
            {
                fillCol = SD.Color.FromArgb(60, 30, 30, 32);
                strokeCol = SD.Color.FromArgb(95, 120, 120, 120);
                arrowCol = SD.Color.FromArgb(95, 120, 120, 120);
            }
            else
            {
                fillCol = isHover ? SD.Color.FromArgb(170, 65, 65, 70) : SD.Color.FromArgb(110, 35, 35, 38);
                strokeCol = isHover ? SD.Color.White : SD.Color.FromArgb(190, 180, 200, 220);
                arrowCol = isHover ? SD.Color.White : SD.Color.FromArgb(220, 220, 230, 240);
            }

            display.Draw2dRectangle(rect, strokeCol, 1, fillCol);

            int mx = rect.X + rect.Width / 2;
            int my = rect.Y + rect.Height / 2;

            SD.Point pTop;
            SD.Point pTip;
            SD.Point pBot;

            if (direction == "prev")
            {
                pTop = new SD.Point(mx + 3, my - 5);
                pTip = new SD.Point(mx - 3, my);
                pBot = new SD.Point(mx + 3, my + 5);
            }
            else
            {
                pTop = new SD.Point(mx - 3, my - 5);
                pTip = new SD.Point(mx + 3, my);
                pBot = new SD.Point(mx - 3, my + 5);
            }

            display.Draw2dLine(pTop, pTip, arrowCol, 1.8f);
            display.Draw2dLine(pTip, pBot, arrowCol, 1.8f);
        }

        private static void DrawHomeIcon(DisplayPipeline display, SD.Rectangle rect, bool isHover)
        {
            SD.Color fillCol = isHover ? SD.Color.FromArgb(170, 65, 65, 70) : SD.Color.FromArgb(110, 35, 35, 38);
            SD.Color strokeCol = isHover ? SD.Color.White : SD.Color.FromArgb(190, 180, 200, 220);
            SD.Color iconCol = isHover ? SD.Color.White : SD.Color.FromArgb(220, 220, 230, 240);

            display.Draw2dRectangle(rect, strokeCol, 1, fillCol);

            int mx = rect.X + rect.Width / 2;
            int my = rect.Y + rect.Height / 2;

            // Roof
            SD.Point roofLeft = new SD.Point(mx - 6, my);
            SD.Point roofPeak = new SD.Point(mx, my - 5);
            SD.Point roofRight = new SD.Point(mx + 6, my);
            display.Draw2dLine(roofLeft, roofPeak, iconCol, 1.6f);
            display.Draw2dLine(roofPeak, roofRight, iconCol, 1.6f);

            // House walls and floor
            SD.Point wallTopLeft = new SD.Point(mx - 4, my);
            SD.Point wallBotLeft = new SD.Point(mx - 4, my + 5);
            SD.Point wallBotRight = new SD.Point(mx + 4, my + 5);
            SD.Point wallTopRight = new SD.Point(mx + 4, my);
            display.Draw2dLine(wallTopLeft, wallBotLeft, iconCol, 1.5f);
            display.Draw2dLine(wallBotLeft, wallBotRight, iconCol, 1.5f);
            display.Draw2dLine(wallBotRight, wallTopRight, iconCol, 1.5f);
        }

        private static void DrawSaveIcon(DisplayPipeline display, SD.Rectangle rect, bool isHover)
        {
            SD.Color fillCol = isHover ? SD.Color.FromArgb(170, 65, 65, 70) : SD.Color.FromArgb(110, 35, 35, 38);
            SD.Color strokeCol = isHover ? SD.Color.White : SD.Color.FromArgb(190, 180, 200, 220);
            SD.Color iconCol = isHover ? SD.Color.White : SD.Color.FromArgb(220, 220, 230, 240);

            display.Draw2dRectangle(rect, strokeCol, 1, fillCol);

            int mx = rect.X + rect.Width / 2;
            int my = rect.Y + rect.Height / 2;

            // Floppy disk outer outline with beveled top-right corner
            SD.Point tl = new SD.Point(mx - 5, my - 5);
            SD.Point trBevel = new SD.Point(mx + 3, my - 5);
            SD.Point rtBevel = new SD.Point(mx + 5, my - 3);
            SD.Point br = new SD.Point(mx + 5, my + 5);
            SD.Point bl = new SD.Point(mx - 5, my + 5);
            display.Draw2dLine(tl, trBevel, iconCol, 1.5f);
            display.Draw2dLine(trBevel, rtBevel, iconCol, 1.5f);
            display.Draw2dLine(rtBevel, br, iconCol, 1.5f);
            display.Draw2dLine(br, bl, iconCol, 1.5f);
            display.Draw2dLine(bl, tl, iconCol, 1.5f);

            // Top shutter notch
            display.Draw2dLine(new SD.Point(mx - 3, my - 5), new SD.Point(mx - 3, my - 1), iconCol, 1.2f);
            display.Draw2dLine(new SD.Point(mx - 3, my - 1), new SD.Point(mx + 2, my - 1), iconCol, 1.2f);
            display.Draw2dLine(new SD.Point(mx + 2, my - 1), new SD.Point(mx + 2, my - 5), iconCol, 1.2f);

            // Bottom label box
            display.Draw2dLine(new SD.Point(mx - 3, my + 5), new SD.Point(mx - 3, my + 1), iconCol, 1.2f);
            display.Draw2dLine(new SD.Point(mx - 3, my + 1), new SD.Point(mx + 3, my + 1), iconCol, 1.2f);
            display.Draw2dLine(new SD.Point(mx + 3, my + 1), new SD.Point(mx + 3, my + 5), iconCol, 1.2f);
        }

        protected override void DrawForeground(DrawEventArgs e)
        {
            try
            {
                RhinoDoc doc = RhinoDoc.ActiveDoc;
                RhinoView activeView = doc?.Views?.ActiveView;
                if (activeView == null || e.Viewport.Id != activeView.ActiveViewportID)
                    return;

                SyncCPlaneHistory(e.Viewport);
                (List<ProjectedAxis> axes, double cx, double cy) = GetProjectedAxes(e.Viewport);

                // 1. Outer reference ring
                SD.Color ringColor = IsHovered
                    ? SD.Color.FromArgb(180, 220, 220, 220)
                    : SD.Color.FromArgb(110, 180, 180, 180);
                Draw2dCircle(e.Display, cx, cy, Radius + 12.0, ringColor, 1.5, 36);

                SD.Point centerPt = new SD.Point((int)cx, (int)cy);

                // 2. Axes and endpoints
                foreach (ProjectedAxis item in axes)
                {
                    SD.Point endPt = new SD.Point((int)item.X, (int)item.Y);
                    bool isTarget = string.Equals(HoverAxis, item.Name, StringComparison.Ordinal);

                    if (item.IsPos)
                    {
                        float lineW = isTarget ? 3.0f : 2.0f;
                        e.Display.Draw2dLine(centerPt, endPt, item.Color, lineW);
                    }

                    double nodeR = isTarget ? 9.0 : (item.IsPos ? 7.5 : 5.0);
                    SD.Color nodeCol = isTarget ? SD.Color.White : item.Color;
                    Draw2dCircle(e.Display, item.X, item.Y, nodeR, nodeCol, isTarget ? 2.0 : 1.5, 16);

                    if (item.IsPos || isTarget)
                    {
                        RG.Point2d textPt = new RG.Point2d(item.X, item.Y);
                        e.Display.Draw2dText(item.Name, nodeCol, textPt, true, 11, "Arial");
                    }
                }

                // 3. Top CPlane history navigation arrows, bottom-left Home icon, and bottom-right Save CPlane icon
                CompassButtonRects rects = GetButtonRects(e.Viewport);
                (bool canPrev, bool canNext) = GetHistoryState(e.Viewport);
                DrawArrowIcon(e.Display, rects.Prev, "prev", canPrev, HoverBtn == "prev_cp");
                DrawArrowIcon(e.Display, rects.Next, "next", canNext, HoverBtn == "next_cp");
                DrawHomeIcon(e.Display, rects.Home, HoverBtn == "home_view");
                DrawSaveIcon(e.Display, rects.SaveCp, HoverBtn == "save_cp");

                // 4. Bottom control buttons
                string planeText = UseCPlane ? "CPlane" : "World";
                SD.Color planeCol = UseCPlane
                    ? SD.Color.FromArgb(200, 120, 200, 255)
                    : SD.Color.FromArgb(200, 220, 180, 100);
                DrawButton(e.Display, rects.Plane, planeText, HoverBtn == "plane", planeCol);

                bool isPersp = e.Viewport.IsPerspectiveProjection;
                string projText = isPersp ? "透视" : "平行";
                SD.Color projCol = isPersp
                    ? SD.Color.FromArgb(200, 180, 220, 160)
                    : SD.Color.FromArgb(200, 210, 210, 210);
                DrawButton(e.Display, rects.Proj, projText, HoverBtn == "proj", projCol);

                SD.Color viewCpCol = SD.Color.FromArgb(200, 230, 160, 210);
                DrawButton(e.Display, rects.ViewCp, "视图建平面", HoverBtn == "view_cp", viewCpCol);

                SD.Color flipCol = SD.Color.FromArgb(200, 240, 185, 115);
                DrawButton(e.Display, rects.Flip, "反转视图", HoverBtn == "flip_view", flipCol);

                string autoText = AutoAlignCPlane ? "平面随动:开" : "平面随动:关";
                SD.Color autoCol = AutoAlignCPlane
                    ? SD.Color.FromArgb(210, 110, 230, 200)
                    : SD.Color.FromArgb(140, 150, 150, 150);
                DrawButton(e.Display, rects.AutoCp, autoText, HoverBtn == "auto_cp", autoCol);

                (double sx, double sy) = GetDisplayModeScale(e.Viewport);
                bool isScaled = Math.Abs(sx - 1.0) > 1e-3 || Math.Abs(sy - 1.0) > 1e-3;
                string scaleText = isScaled ? $"恢复 {sx:0.00}×{sy:0.00}" : "压缩视图";
                SD.Color scaleCol = isScaled
                    ? SD.Color.FromArgb(235, 110, 200, 255)
                    : SD.Color.FromArgb(200, 110, 185, 255);
                DrawButton(e.Display, rects.Scale, scaleText, HoverBtn == "scale_view", scaleCol, isScaled);
            }
            catch (Exception ex)
            {
                if (!_errPrinted)
                {
                    _errPrinted = true;
                    RhinoApp.WriteLine("DrawForeground 内部报错:\n" + ex);
                }
            }
        }
    }
}
