using System;
using System.Collections.Generic;
using SD = System.Drawing;
using Rhino;
using Rhino.Display;
using RG = Rhino.Geometry;
using Rhino.UI;

namespace BlenderCompass
{
    internal sealed class CPlaneCompassMouse : MouseCallback
    {
        private enum ScaleDragAxis
        {
            None,
            Horizontal,
            Vertical
        }

        private readonly CPlaneCompassConduit _conduit;
        private bool _isPressed;
        private bool _isDragging;
        private string _pressedBtn;
        private MouseButton? _pressedMouseBtn;
        private bool _flipLrToggle;
        private bool _flipUdToggle;
        private SD.Point _lastPt;
        private SD.Point _downPt;
        private ScaleDragAxis _scaleDragAxis;
        private double _scaleStartX = 1.0;
        private double _scaleStartY = 1.0;

        public CPlaneCompassMouse(CPlaneCompassConduit conduit)
        {
            _conduit = conduit ?? throw new ArgumentNullException(nameof(conduit));
        }

        private (bool InCompass, ProjectedAxis HitAxis, string HitBtn) HitTest(RhinoView view, SD.Point pt)
        {
            RhinoViewport vp = view.ActiveViewport;
            _conduit.SyncCPlaneHistory(vp);
            CompassButtonRects rects = _conduit.GetButtonRects(vp);
            (bool canPrev, bool canNext) = _conduit.GetHistoryState(vp);

            if (rects.Prev.Contains(pt.X, pt.Y))
                return (false, null, canPrev ? "prev_cp" : null);
            if (rects.Next.Contains(pt.X, pt.Y))
                return (false, null, canNext ? "next_cp" : null);
            if (rects.Home.Contains(pt.X, pt.Y))
                return (false, null, "home_view");
            if (rects.SaveCp.Contains(pt.X, pt.Y))
                return (false, null, "save_cp");
            if (rects.Plane.Contains(pt.X, pt.Y))
                return (false, null, "plane");
            if (rects.Proj.Contains(pt.X, pt.Y))
                return (false, null, "proj");
            if (rects.ViewCp.Contains(pt.X, pt.Y))
                return (false, null, "view_cp");
            if (rects.Flip.Contains(pt.X, pt.Y))
                return (false, null, "flip_view");
            if (rects.AutoCp.Contains(pt.X, pt.Y))
                return (false, null, "auto_cp");
            if (rects.Scale.Contains(pt.X, pt.Y))
                return (false, null, "scale_view");

            (List<ProjectedAxis> axes, double cx, double cy) = _conduit.GetProjectedAxes(vp);
            double distCenter = Hypot(pt.X - cx, pt.Y - cy);
            bool inCompass = distCenter <= (_conduit.Radius + 16.0);

            ProjectedAxis hitAxis = null;
            if (inCompass)
            {
                for (int i = axes.Count - 1; i >= 0; i--)
                {
                    ProjectedAxis item = axes[i];
                    if (Hypot(pt.X - item.X, pt.Y - item.Y) <= 12.0)
                    {
                        hitAxis = item;
                        break;
                    }
                }
            }

            return (inCompass, hitAxis, null);
        }

        protected override void OnMouseDown(MouseCallbackEventArgs e)
        {
            if (e.View == null)
                return;

            if (e.MouseButton != MouseButton.Left && e.MouseButton != MouseButton.Right)
                return;

            (bool inCompass, _, string btn) = HitTest(e.View, e.ViewportPoint);

            // Right-click is only intercepted on flip_view, scale_view, and save_cp; preserve native Rhino right-click elsewhere.
            if (e.MouseButton == MouseButton.Right)
            {
                if (btn == "flip_view" || btn == "scale_view" || btn == "save_cp")
                {
                    _pressedBtn = btn;
                    _pressedMouseBtn = e.MouseButton;
                    _isPressed = true;
                    _isDragging = false;
                    e.Cancel = true;
                }
                return;
            }

            if (btn != null)
            {
                _pressedBtn = btn;
                _pressedMouseBtn = e.MouseButton;
                _isPressed = true;
                _isDragging = false;
                if (btn == "scale_view")
                {
                    _downPt = e.ViewportPoint;
                    _lastPt = e.ViewportPoint;
                    _scaleDragAxis = ScaleDragAxis.None;
                    (_scaleStartX, _scaleStartY) = CPlaneCompassConduit.GetDisplayModeScale(e.View.ActiveViewport);
                }
                e.Cancel = true;
                return;
            }

            if (inCompass)
            {
                _pressedBtn = null;
                _pressedMouseBtn = e.MouseButton;
                _isPressed = true;
                _isDragging = false;
                _downPt = e.ViewportPoint;
                _lastPt = e.ViewportPoint;
                e.Cancel = true;
            }
        }

        protected override void OnMouseMove(MouseCallbackEventArgs e)
        {
            if (e.View == null)
                return;

            if (_isPressed)
            {
                if (_pressedBtn == "scale_view" && _pressedMouseBtn == MouseButton.Left)
                {
                    int totalDx = e.ViewportPoint.X - _downPt.X;
                    int totalDy = e.ViewportPoint.Y - _downPt.Y;

                    if (!_isDragging && Hypot(totalDx, totalDy) > 3.0)
                    {
                        _isDragging = true;
                        _scaleDragAxis = Math.Abs(totalDx) >= Math.Abs(totalDy)
                            ? ScaleDragAxis.Horizontal
                            : ScaleDragAxis.Vertical;
                    }

                    if (_isDragging)
                    {
                        double newSx = _scaleStartX;
                        double newSy = _scaleStartY;

                        if (_scaleDragAxis == ScaleDragAxis.Horizontal)
                            newSx = Clamp(_scaleStartX * Math.Exp(totalDx * 0.008), 0.05, 10.0);
                        else if (_scaleDragAxis == ScaleDragAxis.Vertical)
                            newSy = Clamp(_scaleStartY * Math.Exp(-totalDy * 0.008), 0.05, 10.0);

                        if (_conduit.SetDisplayModeScale(e.View.ActiveViewport, newSx, newSy))
                            RhinoDoc.ActiveDoc?.Views?.Redraw();
                    }

                    _lastPt = e.ViewportPoint;
                    e.Cancel = true;
                    return;
                }

                if (_pressedBtn != null)
                {
                    e.Cancel = true;
                    return;
                }

                int dx = e.ViewportPoint.X - _lastPt.X;
                int dy = e.ViewportPoint.Y - _lastPt.Y;

                if (!_isDragging)
                {
                    if (Hypot(e.ViewportPoint.X - _downPt.X, e.ViewportPoint.Y - _downPt.Y) > 3.0)
                        _isDragging = true;
                }

                if (_isDragging)
                {
                    RhinoViewport vp = e.View.ActiveViewport;
                    RG.Plane plane = _conduit.GetActivePlane(vp);
                    RG.Point3d target = vp.CameraTarget;

                    if (dx != 0)
                        vp.Rotate(-dx * 0.01, plane.ZAxis, target);
                    if (dy != 0)
                        vp.Rotate(-dy * 0.01, vp.CameraX, target);

                    e.View.Redraw();
                }

                _lastPt = e.ViewportPoint;
                e.Cancel = true;
                return;
            }

            (bool inCompass, ProjectedAxis hitAxis, string btn) = HitTest(e.View, e.ViewportPoint);
            string newHoverAxis = hitAxis?.Name;
            if (inCompass != _conduit.IsHovered
                || !string.Equals(newHoverAxis, _conduit.HoverAxis, StringComparison.Ordinal)
                || !string.Equals(btn, _conduit.HoverBtn, StringComparison.Ordinal))
            {
                _conduit.IsHovered = inCompass;
                _conduit.HoverAxis = newHoverAxis;
                _conduit.HoverBtn = btn;
                e.View.Redraw();
            }
        }

        protected override void OnMouseUp(MouseCallbackEventArgs e)
        {
            if (!_isPressed)
                return;

            MouseButton? mouseBtn = _pressedMouseBtn;
            _isPressed = false;
            _pressedMouseBtn = null;
            e.Cancel = true;

            if (e.View == null)
            {
                _pressedBtn = null;
                _isDragging = false;
                return;
            }

            // 1. Handle button clicks and scale_view drag completion
            if (_pressedBtn != null)
            {
                if (_pressedBtn == "scale_view")
                {
                    RhinoViewport vp = e.View.ActiveViewport;
                    if (_isDragging)
                    {
                        (double curSx, double curSy) = CPlaneCompassConduit.GetDisplayModeScale(vp);
                        Guid modeId = vp.DisplayMode?.Id ?? Guid.Empty;
                        if (modeId != Guid.Empty && (Math.Abs(curSx - 1.0) > 1e-3 || Math.Abs(curSy - 1.0) > 1e-3))
                            _conduit.LastCustomViewScales[modeId] = (curSx, curSy);
                    }
                    else
                    {
                        (_, _, string btn) = HitTest(e.View, e.ViewportPoint);
                        if (btn == "scale_view")
                        {
                            if (mouseBtn == MouseButton.Right || CPlaneCompassConduit.IsDisplayModeScaled(vp))
                                ResetViewScale(vp);
                            else
                                ApplyQuickViewScale(vp);

                            RhinoDoc.ActiveDoc?.Views?.Redraw();
                        }
                    }

                    _pressedBtn = null;
                    _isDragging = false;
                    _scaleDragAxis = ScaleDragAxis.None;
                    return;
                }

                (_, _, string hitBtn) = HitTest(e.View, e.ViewportPoint);
                if (hitBtn == _pressedBtn)
                {
                    RhinoViewport vp = e.View.ActiveViewport;
                    switch (hitBtn)
                    {
                        case "prev_cp":
                            StepCPlaneHistory(vp, -1);
                            break;
                        case "next_cp":
                            StepCPlaneHistory(vp, 1);
                            break;
                        case "home_view":
                            ResetToHomeView(vp);
                            break;
                        case "save_cp":
                            if (mouseBtn == MouseButton.Right)
                                RhinoApp.RunScript("_NamedCPlane", false);
                            else
                                SaveCurrentCPlane(e.View.Document ?? RhinoDoc.ActiveDoc, vp);
                            break;
                        case "plane":
                            ToggleCPlaneWorld(vp);
                            break;
                        case "proj":
                            if (vp.IsPerspectiveProjection)
                                vp.ChangeToParallelProjection(true);
                            else
                                vp.ChangeToPerspectiveProjection(true, 50.0);
                            break;
                        case "view_cp":
                            SetCPlaneToView(vp);
                            break;
                        case "flip_view":
                            FlipViewMacro(mouseBtn);
                            break;
                        case "auto_cp":
                            _conduit.AutoAlignCPlane = !_conduit.AutoAlignCPlane;
                            break;
                    }

                    e.View.Redraw();
                }

                _pressedBtn = null;
                return;
            }

            // 2. Handle axis node clicks (including second-click opposite view flip)
            if (!_isDragging)
            {
                (_, ProjectedAxis hitAxis, _) = HitTest(e.View, e.ViewportPoint);
                if (hitAxis != null)
                    AlignCamera(e.View, hitAxis);
            }

            _isDragging = false;
        }

        private void FlipViewMacro(MouseButton? mouseBtn)
        {
            string cmd;
            if (mouseBtn == MouseButton.Left)
            {
                cmd = !_flipLrToggle ? "-RotateView a 180 l" : "-RotateView a 180 r";
                _flipLrToggle = !_flipLrToggle;
            }
            else
            {
                cmd = !_flipUdToggle ? "-RotateView a 180 u" : "-RotateView a 180 d";
                _flipUdToggle = !_flipUdToggle;
            }

            RhinoApp.RunScript(cmd, false);
        }

        private void StepCPlaneHistory(RhinoViewport vp, int delta)
        {
            Guid vpId = vp.Id;
            if (!_conduit.CpHistory.TryGetValue(vpId, out List<RG.Plane> hist))
                return;

            int newIdx = _conduit.CpIndex[vpId] + delta;
            if (newIdx >= 0 && newIdx < hist.Count)
            {
                _conduit.CpIndex[vpId] = newIdx;
                RG.Plane targetPlane = hist[newIdx];
                vp.SetConstructionPlane(targetPlane);
                _conduit.UseCPlane = !CPlaneCompassConduit.PlanesEqual(targetPlane, RG.Plane.WorldXY);
            }
        }

        private void ToggleCPlaneWorld(RhinoViewport vp)
        {
            if (_conduit.UseCPlane)
            {
                _conduit.SavedCPlanes[vp.Id] = vp.ConstructionPlane();
                vp.SetConstructionPlane(RG.Plane.WorldXY);
                _conduit.UseCPlane = false;
            }
            else
            {
                if (_conduit.SavedCPlanes.TryGetValue(vp.Id, out RG.Plane savedPlane))
                    vp.SetConstructionPlane(savedPlane);
                _conduit.UseCPlane = true;
            }
        }

        private void SetCPlaneToView(RhinoViewport vp)
        {
            RG.Plane newPlane = new RG.Plane(vp.CameraTarget, vp.CameraX, vp.CameraY);
            vp.SetConstructionPlane(newPlane);
            _conduit.SavedCPlanes[vp.Id] = newPlane;
            _conduit.UseCPlane = true;
        }

        private void ResetToHomeView(RhinoViewport vp)
        {
            _conduit.SetDisplayModeScale(vp, 1.0, 1.0);

            RG.Plane currentCp = vp.ConstructionPlane();
            if (!CPlaneCompassConduit.PlanesEqual(currentCp, RG.Plane.WorldXY))
                _conduit.SavedCPlanes[vp.Id] = currentCp;

            vp.SetConstructionPlane(RG.Plane.WorldXY);
            _conduit.UseCPlane = false;
            RhinoApp.RunScript("'_SetView _World _Perspective", false);
        }

        private static void SaveCurrentCPlane(RhinoDoc doc, RhinoViewport vp)
        {
            if (doc == null || vp == null)
                return;

            int index = 1;
            string name;
            do
            {
                name = $"CPlane {index:D2}";
                index++;
            } while (doc.NamedConstructionPlanes.Find(name) >= 0);

            int addedIndex = doc.NamedConstructionPlanes.Add(name, vp.ConstructionPlane());
            if (addedIndex >= 0)
                RhinoApp.WriteLine($"已保存工作平面: {name}");
            else
                RhinoApp.WriteLine("保存工作平面失败。");
        }

        private void ApplyQuickViewScale(RhinoViewport vp)
        {
            double sx = 0.35;
            double sy = 1.0;
            Guid modeId = vp.DisplayMode?.Id ?? Guid.Empty;
            if (modeId != Guid.Empty && _conduit.LastCustomViewScales.TryGetValue(modeId, out var last))
            {
                sx = last.ScaleX;
                sy = last.ScaleY;
            }

            _conduit.SetDisplayModeScale(vp, sx, sy);
        }

        private void ResetViewScale(RhinoViewport vp)
        {
            _conduit.SetDisplayModeScale(vp, 1.0, 1.0);
        }

        private void AlignCamera(RhinoView view, ProjectedAxis axisItem)
        {
            RhinoViewport vp = view.ActiveViewport;
            RG.Point3d target = vp.CameraTarget;

            RG.Vector3d axisVec = new RG.Vector3d(axisItem.Vec);
            axisVec.Unitize();

            RG.Vector3d curDir = vp.CameraLocation - target;
            bool isAlreadyAligned = curDir.Unitize() && (curDir * axisVec) > 0.99;

            // In World mode, delegate to Rhino's native '_SetView _World command.
            if (!_conduit.UseCPlane)
            {
                string targetAxis = isAlreadyAligned ? GetOppositeAxisName(axisItem.Name) : axisItem.Name;
                string viewOpt = GetWorldViewOption(targetAxis);
                if (viewOpt != null)
                    RhinoApp.RunScript($"'_SetView _World {viewOpt}", false);
                return;
            }

            // In CPlane mode, align the camera relative to the active CPlane.
            RG.Plane plane = _conduit.GetActivePlane(vp);
            double dist = vp.CameraLocation.DistanceTo(target);
            if (dist < 1e-3)
                dist = 50.0;

            if (isAlreadyAligned)
                axisVec = -axisVec;

            RG.Point3d newCamLoc = target + axisVec * dist;
            RG.Vector3d camUp = (axisItem.Name == "Z" || axisItem.Name == "-Z") ? plane.YAxis : plane.ZAxis;

            if (Math.Abs(curDir * camUp) > 0.98 || Math.Abs(axisVec * vp.CameraUp) > 0.98)
                vp.CameraUp = plane.XAxis;

            vp.SetCameraLocations(target, newCamLoc);
            vp.CameraUp = camUp;

            // If auto-align CPlane is enabled, rotate the CPlane around its origin to face the new view.
            if (_conduit.AutoAlignCPlane)
            {
                RG.Plane newCp = new RG.Plane(plane.Origin, vp.CameraX, vp.CameraY);
                vp.SetConstructionPlane(newCp);
                _conduit.SavedCPlanes[vp.Id] = newCp;
                _conduit.UseCPlane = true;
            }

            view.Redraw();
        }

        private static string GetOppositeAxisName(string axisName)
        {
            switch (axisName)
            {
                case "X": return "-X";
                case "-X": return "X";
                case "Y": return "-Y";
                case "-Y": return "Y";
                case "Z": return "-Z";
                case "-Z": return "Z";
                default: return axisName;
            }
        }

        private static string GetWorldViewOption(string axisName)
        {
            switch (axisName)
            {
                case "Z": return "_Top";
                case "-Z": return "_Bottom";
                case "X": return "_Right";
                case "-X": return "_Left";
                case "-Y": return "_Front";
                case "Y": return "_Back";
                default: return null;
            }
        }

        private static double Hypot(double dx, double dy)
        {
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min)
                return min;
            if (value > max)
                return max;
            return value;
        }
    }
}
