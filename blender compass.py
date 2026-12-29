#! python 3
import math
import traceback
import System
import System.Drawing as sd
import Rhino
import Rhino.Geometry as rg
import scriptcontext as sc

STICKY_KEY = "CPLANE_ALIAS_COMPASS"


def _planes_equal(p1, p2, tol=1e-4):
    if p1 is None or p2 is None:
        return False
    return (
        p1.Origin.DistanceTo(p2.Origin) < tol
        and (p1.XAxis * p2.XAxis) > 0.9999
        and (p1.YAxis * p2.YAxis) > 0.9999
    )


class CPlaneCompassConduit(Rhino.Display.DisplayConduit):
    def __init__(self):
        super().__init__()
        self.radius = 42.0
        self.margin_right = 76.0
        self.margin_top = 74.0
        self.use_cplane = True         # True: 工作平面 | False: 世界平面
        self.auto_align_cplane = True  # True: 点击轴向切换视图时同步旋转工作平面
        self.saved_cplanes = {}        # 按视口 ID 记忆自定义工作平面
        self.cp_history = {}           # 按视口 ID 记录工作平面历史列表
        self.cp_index = {}             # 按视口 ID 记录当前历史索引
        self.modified_display_modes = set()  # Display modes whose View Scaling was modified
        self.last_custom_view_scales = {}    # Per-display-mode last custom (scaleX, scaleY) for quick toggle
        self.hover_axis = None         # 悬停的轴名称
        self.hover_btn = None          # 悬停的按钮
        self.is_hovered = False        # 鼠标是否在罗盘圆内
        self._err_printed = False

    def get_center(self, viewport):
        w = viewport.Size.Width
        return (w - self.margin_right, self.margin_top)

    def get_active_plane(self, viewport):
        return viewport.ConstructionPlane() if self.use_cplane else rg.Plane.WorldXY

    def sync_cplane_history(self, viewport):
        """自动监测视口工作平面变化并更新历史栈（最多保留 10 个）"""
        vp_id = viewport.Id
        cur_cp = viewport.ConstructionPlane()

        if vp_id not in self.cp_history:
            self.cp_history[vp_id] = [cur_cp]
            self.cp_index[vp_id] = 0
            return

        hist = self.cp_history[vp_id]
        idx = self.cp_index[vp_id]
        if not _planes_equal(hist[idx], cur_cp):
            del hist[idx + 1:]
            hist.append(cur_cp)
            if len(hist) > 10:
                hist.pop(0)
            self.cp_index[vp_id] = len(hist) - 1

    def get_history_state(self, viewport):
        """返回 (是否有上一个工作平面, 是否有下一个工作平面)"""
        vp_id = viewport.Id
        if vp_id not in self.cp_history:
            return False, False
        idx = self.cp_index[vp_id]
        total = len(self.cp_history[vp_id])
        return (idx > 0), (idx < total - 1)

    def get_button_rects(self, viewport):
        """返回所有功能按钮的 2D 矩形区域"""
        cx, cy = self.get_center(viewport)

        # 顶部左右两侧：上一个 / 下一个工作平面图标
        icon_size = 20
        top_y = int(cy - self.radius - 14)
        rect_prev = sd.Rectangle(int(cx - self.radius - 14), top_y, icon_size, icon_size)
        rect_next = sd.Rectangle(int(cx + self.radius - 6), top_y, icon_size, icon_size)

        # 坐标左下角：Home（恢复世界透视视图）
        home_y = int(cy + self.radius - 6)
        rect_home = sd.Rectangle(rect_prev.X, home_y, icon_size, icon_size)

        # 底部第一行：CPlane/World 与 透视/平行
        btn_y1 = int(cy + self.radius + 18)
        btn_w = 50
        btn_h = 20
        gap = 6
        full_w = btn_w * 2 + gap
        rect_plane = sd.Rectangle(int(cx - btn_w - gap / 2), btn_y1, btn_w, btn_h)
        rect_proj  = sd.Rectangle(int(cx + gap / 2), btn_y1, btn_w, btn_h)

        # 底部第二行：视图建平面
        btn_y2 = btn_y1 + btn_h + 5
        rect_view_cp = sd.Rectangle(rect_plane.X, btn_y2, full_w, btn_h)

        # 底部第三行：反转视图（左键水平翻转 / 右键垂直翻转）
        btn_y3 = btn_y2 + btn_h + 5
        rect_flip = sd.Rectangle(rect_plane.X, btn_y3, full_w, btn_h)

        # 底部第四行：切视图时同步旋转工作平面开关
        btn_y4 = btn_y3 + btn_h + 5
        rect_auto_cp = sd.Rectangle(rect_plane.X, btn_y4, full_w, btn_h)

        # Row 5: Non-proportional view scaling (Display Mode View Scaling)
        btn_y5 = btn_y4 + btn_h + 5
        rect_scale = sd.Rectangle(rect_plane.X, btn_y5, full_w, btn_h)

        return rect_prev, rect_next, rect_home, rect_plane, rect_proj, rect_view_cp, rect_flip, rect_auto_cp, rect_scale

    @staticmethod
    def get_display_mode_scale(viewport):
        if viewport and viewport.DisplayMode:
            mode = Rhino.Display.DisplayModeDescription.GetDisplayMode(viewport.DisplayMode.Id)
            if mode and mode.DisplayAttributes and mode.DisplayAttributes.ViewSpecificAttributes:
                sx = mode.DisplayAttributes.ViewSpecificAttributes.HorizontalViewportScale
                sy = mode.DisplayAttributes.ViewSpecificAttributes.VerticalViewportScale
                return (sx if sx > 0.0 else 1.0), (sy if sy > 0.0 else 1.0)
        return 1.0, 1.0

    @staticmethod
    def is_display_mode_scaled(viewport):
        sx, sy = CPlaneCompassConduit.get_display_mode_scale(viewport)
        return abs(sx - 1.0) > 1e-3 or abs(sy - 1.0) > 1e-3

    def set_display_mode_scale(self, viewport, sx, sy):
        if not viewport or not viewport.DisplayMode:
            return False
        mode = Rhino.Display.DisplayModeDescription.GetDisplayMode(viewport.DisplayMode.Id)
        if not mode or not mode.DisplayAttributes or not mode.DisplayAttributes.ViewSpecificAttributes:
            return False
        cur_sx = mode.DisplayAttributes.ViewSpecificAttributes.HorizontalViewportScale
        cur_sy = mode.DisplayAttributes.ViewSpecificAttributes.VerticalViewportScale
        if abs(cur_sx - sx) <= 1e-3 and abs(cur_sy - sy) <= 1e-3:
            return False
        mode.DisplayAttributes.ViewSpecificAttributes.HorizontalViewportScale = sx
        mode.DisplayAttributes.ViewSpecificAttributes.VerticalViewportScale = sy
        Rhino.Display.DisplayModeDescription.UpdateDisplayMode(mode)
        if abs(sx - 1.0) > 1e-3 or abs(sy - 1.0) > 1e-3:
            self.modified_display_modes.add(mode.Id)
        else:
            self.modified_display_modes.discard(mode.Id)
        return True

    def restore_all_modified_display_modes(self):
        for mode_id in list(self.modified_display_modes):
            mode = Rhino.Display.DisplayModeDescription.GetDisplayMode(mode_id)
            if mode and mode.DisplayAttributes and mode.DisplayAttributes.ViewSpecificAttributes:
                mode.DisplayAttributes.ViewSpecificAttributes.HorizontalViewportScale = 1.0
                mode.DisplayAttributes.ViewSpecificAttributes.VerticalViewportScale = 1.0
                Rhino.Display.DisplayModeDescription.UpdateDisplayMode(mode)
        self.modified_display_modes.clear()

    def get_projected_axes(self, viewport):
        plane = self.get_active_plane(viewport)
        cam_x = viewport.CameraX
        cam_y = viewport.CameraY
        cam_z = viewport.CameraZ
        cx, cy = self.get_center(viewport)

        axes_def = [
            ("X",  plane.XAxis,  sd.Color.FromArgb(235, 75, 75),   True),
            ("Y",  plane.YAxis,  sd.Color.FromArgb(85, 205, 85),   True),
            ("Z",  plane.ZAxis,  sd.Color.FromArgb(75, 145, 245),  True),
            ("-X", -plane.XAxis, sd.Color.FromArgb(150, 60, 60),   False),
            ("-Y", -plane.YAxis, sd.Color.FromArgb(60, 130, 60),   False),
            ("-Z", -plane.ZAxis, sd.Color.FromArgb(60, 95, 155),   False),
        ]

        projected = []
        for name, vec, color, is_pos in axes_def:
            px = cx + (vec * cam_x) * self.radius
            py = cy - (vec * cam_y) * self.radius
            depth = vec * cam_z
            projected.append({
                "name": name,
                "vec": vec,
                "x": px,
                "y": py,
                "depth": depth,
                "color": color,
                "is_pos": is_pos
            })

        projected.sort(key=lambda item: item["depth"])
        return projected, cx, cy

    def _draw_2d_circle(self, display, cx, cy, r, color, thickness=1.5, segments=32):
        pts = []
        for i in range(segments + 1):
            ang = 2.0 * math.pi * i / segments
            pts.append(sd.Point(int(cx + r * math.cos(ang)), int(cy + r * math.sin(ang))))
        for i in range(segments):
            display.Draw2dLine(pts[i], pts[i + 1], color, float(thickness))

    def _draw_button(self, display, rect, text, is_hover, accent_color, is_active=False):
        if is_active:
            fill_col = sd.Color.FromArgb(205, 50, 120, 190) if is_hover else sd.Color.FromArgb(165, 35, 95, 155)
            stroke_col = sd.Color.White if is_hover else accent_color
            text_col = sd.Color.White
        else:
            fill_col = sd.Color.FromArgb(170, 65, 65, 70) if is_hover else sd.Color.FromArgb(110, 35, 35, 38)
            stroke_col = sd.Color.White if is_hover else accent_color
            text_col = stroke_col
        display.Draw2dRectangle(rect, stroke_col, 1, fill_col)
        text_pt = rg.Point2d(float(rect.X + rect.Width / 2.0), float(rect.Y + rect.Height / 2.0))
        display.Draw2dText(text, text_col, text_pt, True, 10, "Arial")

    def _draw_arrow_icon(self, display, rect, direction, enabled, is_hover):
        """绘制顶部左右切换箭头图标（不可用时灰显）"""
        if not enabled:
            fill_col = sd.Color.FromArgb(60, 30, 30, 32)
            stroke_col = sd.Color.FromArgb(95, 120, 120, 120)
            arrow_col = sd.Color.FromArgb(95, 120, 120, 120)
        else:
            fill_col = sd.Color.FromArgb(170, 65, 65, 70) if is_hover else sd.Color.FromArgb(110, 35, 35, 38)
            stroke_col = sd.Color.White if is_hover else sd.Color.FromArgb(190, 180, 200, 220)
            arrow_col = sd.Color.White if is_hover else sd.Color.FromArgb(220, 220, 230, 240)

        display.Draw2dRectangle(rect, stroke_col, 1, fill_col)

        mx = rect.X + rect.Width // 2
        my = rect.Y + rect.Height // 2
        if direction == "prev":
            p_top = sd.Point(mx + 3, my - 5)
            p_tip = sd.Point(mx - 3, my)
            p_bot = sd.Point(mx + 3, my + 5)
        else:
            p_top = sd.Point(mx - 3, my - 5)
            p_tip = sd.Point(mx + 3, my)
            p_bot = sd.Point(mx - 3, my + 5)

        display.Draw2dLine(p_top, p_tip, arrow_col, 1.8)
        display.Draw2dLine(p_tip, p_bot, arrow_col, 1.8)

    def _draw_home_icon(self, display, rect, is_hover):
        """Draw the Home icon button at the bottom-left of the compass."""
        fill_col = sd.Color.FromArgb(170, 65, 65, 70) if is_hover else sd.Color.FromArgb(110, 35, 35, 38)
        stroke_col = sd.Color.White if is_hover else sd.Color.FromArgb(190, 180, 200, 220)
        icon_col = sd.Color.White if is_hover else sd.Color.FromArgb(220, 220, 230, 240)

        display.Draw2dRectangle(rect, stroke_col, 1, fill_col)

        mx = rect.X + rect.Width // 2
        my = rect.Y + rect.Height // 2

        roof_left = sd.Point(mx - 6, my)
        roof_peak = sd.Point(mx, my - 5)
        roof_right = sd.Point(mx + 6, my)
        display.Draw2dLine(roof_left, roof_peak, icon_col, 1.6)
        display.Draw2dLine(roof_peak, roof_right, icon_col, 1.6)

        wall_tl = sd.Point(mx - 4, my)
        wall_bl = sd.Point(mx - 4, my + 5)
        wall_br = sd.Point(mx + 4, my + 5)
        wall_tr = sd.Point(mx + 4, my)
        display.Draw2dLine(wall_tl, wall_bl, icon_col, 1.5)
        display.Draw2dLine(wall_bl, wall_br, icon_col, 1.5)
        display.Draw2dLine(wall_br, wall_tr, icon_col, 1.5)

    def DrawForeground(self, e):
        try:
            active_view = Rhino.RhinoDoc.ActiveDoc.Views.ActiveView
            if not active_view or e.Viewport.Id != active_view.ActiveViewportID:
                return

            self.sync_cplane_history(e.Viewport)
            axes, cx, cy = self.get_projected_axes(e.Viewport)

            # 1. 外圈参考环
            ring_color = sd.Color.FromArgb(180, 220, 220, 220) if self.is_hovered else sd.Color.FromArgb(110, 180, 180, 180)
            self._draw_2d_circle(e.Display, cx, cy, self.radius + 12, ring_color, 1.5, 36)

            center_pt = sd.Point(int(cx), int(cy))

            # 2. 坐标轴与端点
            for item in axes:
                end_pt = sd.Point(int(item["x"]), int(item["y"]))
                is_target = (self.hover_axis == item["name"])

                if item["is_pos"]:
                    line_w = 3.0 if is_target else 2.0
                    e.Display.Draw2dLine(center_pt, end_pt, item["color"], float(line_w))

                node_r = 9.0 if is_target else (7.5 if item["is_pos"] else 5.0)
                node_col = sd.Color.White if is_target else item["color"]
                self._draw_2d_circle(e.Display, item["x"], item["y"], node_r, node_col, 2.0 if is_target else 1.5, 16)

                if item["is_pos"] or is_target:
                    text_pt = rg.Point2d(float(item["x"]), float(item["y"]))
                    e.Display.Draw2dText(item["name"], node_col, text_pt, True, 11, "Arial")

            # 3. 顶部左右工作平面历史切换图标与左下角 Home 图标
            (
                rect_prev,
                rect_next,
                rect_home,
                rect_plane,
                rect_proj,
                rect_view_cp,
                rect_flip,
                rect_auto_cp,
                rect_scale,
            ) = self.get_button_rects(e.Viewport)
            can_prev, can_next = self.get_history_state(e.Viewport)
            self._draw_arrow_icon(e.Display, rect_prev, "prev", can_prev, self.hover_btn == "prev_cp")
            self._draw_arrow_icon(e.Display, rect_next, "next", can_next, self.hover_btn == "next_cp")
            self._draw_home_icon(e.Display, rect_home, self.hover_btn == "home_view")

            # 4. 底部按钮绘制
            plane_text = "CPlane" if self.use_cplane else "World"
            plane_col  = sd.Color.FromArgb(200, 120, 200, 255) if self.use_cplane else sd.Color.FromArgb(200, 220, 180, 100)
            self._draw_button(e.Display, rect_plane, plane_text, self.hover_btn == "plane", plane_col)

            is_persp = e.Viewport.IsPerspectiveProjection
            proj_text = "透视" if is_persp else "平行"
            proj_col  = sd.Color.FromArgb(200, 180, 220, 160) if is_persp else sd.Color.FromArgb(200, 210, 210, 210)
            self._draw_button(e.Display, rect_proj, proj_text, self.hover_btn == "proj", proj_col)

            view_cp_col = sd.Color.FromArgb(200, 230, 160, 210)
            self._draw_button(e.Display, rect_view_cp, "视图建平面", self.hover_btn == "view_cp", view_cp_col)

            flip_col = sd.Color.FromArgb(200, 240, 185, 115)
            self._draw_button(e.Display, rect_flip, "反转视图", self.hover_btn == "flip_view", flip_col)

            auto_text = "平面随动:开" if self.auto_align_cplane else "平面随动:关"
            auto_col  = sd.Color.FromArgb(210, 110, 230, 200) if self.auto_align_cplane else sd.Color.FromArgb(140, 150, 150, 150)
            self._draw_button(e.Display, rect_auto_cp, auto_text, self.hover_btn == "auto_cp", auto_col)

            sx, sy = self.get_display_mode_scale(e.Viewport)
            is_scaled = abs(sx - 1.0) > 1e-3 or abs(sy - 1.0) > 1e-3
            scale_text = f"恢复 {sx:.2f}×{sy:.2f}" if is_scaled else "压缩视图"
            scale_col = sd.Color.FromArgb(235, 110, 200, 255) if is_scaled else sd.Color.FromArgb(200, 110, 185, 255)
            self._draw_button(e.Display, rect_scale, scale_text, self.hover_btn == "scale_view", scale_col, is_scaled)

        except Exception:
            if not self._err_printed:
                self._err_printed = True
                Rhino.RhinoApp.WriteLine("DrawForeground 内部报错:\n" + traceback.format_exc())


class CPlaneCompassMouse(Rhino.UI.MouseCallback):
    def __init__(self, conduit):
        super().__init__()
        self.conduit = conduit
        self.is_pressed = False
        self.is_dragging = False
        self.pressed_btn = None
        self.pressed_mouse_btn = None
        self.flip_lr_toggle = False
        self.flip_ud_toggle = False
        self.last_pt = None
        self.down_pt = None
        self.scale_drag_axis = None
        self.scale_start = (1.0, 1.0)

    def _hit_test(self, view, pt):
        vp = view.ActiveViewport
        self.conduit.sync_cplane_history(vp)
        (
            rect_prev,
            rect_next,
            rect_home,
            rect_plane,
            rect_proj,
            rect_view_cp,
            rect_flip,
            rect_auto_cp,
            rect_scale,
        ) = self.conduit.get_button_rects(vp)
        can_prev, can_next = self.conduit.get_history_state(vp)

        if rect_prev.Contains(pt.X, pt.Y):
            return False, None, ("prev_cp" if can_prev else None)
        if rect_next.Contains(pt.X, pt.Y):
            return False, None, ("next_cp" if can_next else None)
        if rect_home.Contains(pt.X, pt.Y):
            return False, None, "home_view"
        if rect_plane.Contains(pt.X, pt.Y):
            return False, None, "plane"
        if rect_proj.Contains(pt.X, pt.Y):
            return False, None, "proj"
        if rect_view_cp.Contains(pt.X, pt.Y):
            return False, None, "view_cp"
        if rect_flip.Contains(pt.X, pt.Y):
            return False, None, "flip_view"
        if rect_auto_cp.Contains(pt.X, pt.Y):
            return False, None, "auto_cp"
        if rect_scale.Contains(pt.X, pt.Y):
            return False, None, "scale_view"

        axes, cx, cy = self.conduit.get_projected_axes(vp)
        dist_center = math.hypot(pt.X - cx, pt.Y - cy)
        in_compass = dist_center <= (self.conduit.radius + 16)

        hit_axis = None
        if in_compass:
            for item in reversed(axes):
                if math.hypot(pt.X - item["x"], pt.Y - item["y"]) <= 12.0:
                    hit_axis = item
                    break
        return in_compass, hit_axis, None

    def OnMouseDown(self, e):
        if not e.View:
            return
        if e.MouseButton not in (Rhino.UI.MouseButton.Left, Rhino.UI.MouseButton.Right):
            return

        in_compass, _, btn = self._hit_test(e.View, e.ViewportPoint)

        # Intercept right-click only on flip_view and scale_view
        if e.MouseButton == Rhino.UI.MouseButton.Right:
            if btn in ("flip_view", "scale_view"):
                self.pressed_btn = btn
                self.pressed_mouse_btn = e.MouseButton
                self.is_pressed = True
                self.is_dragging = False
                e.Cancel = True
            return

        if btn:
            self.pressed_btn = btn
            self.pressed_mouse_btn = e.MouseButton
            self.is_pressed = True
            self.is_dragging = False
            if btn == "scale_view":
                self.down_pt = e.ViewportPoint
                self.last_pt = e.ViewportPoint
                self.scale_drag_axis = None
                self.scale_start = self.conduit.get_display_mode_scale(e.View.ActiveViewport)
            e.Cancel = True
            return

        if in_compass:
            self.pressed_btn = None
            self.pressed_mouse_btn = e.MouseButton
            self.is_pressed = True
            self.is_dragging = False
            self.down_pt = e.ViewportPoint
            self.last_pt = e.ViewportPoint
            e.Cancel = True

    def OnMouseMove(self, e):
        if not e.View:
            return

        if self.is_pressed:
            if self.pressed_btn == "scale_view" and self.pressed_mouse_btn == Rhino.UI.MouseButton.Left:
                total_dx = e.ViewportPoint.X - self.down_pt.X
                total_dy = e.ViewportPoint.Y - self.down_pt.Y

                if not self.is_dragging and math.hypot(total_dx, total_dy) > 3.0:
                    self.is_dragging = True
                    self.scale_drag_axis = "x" if abs(total_dx) >= abs(total_dy) else "y"

                if self.is_dragging:
                    start_x, start_y = self.scale_start
                    new_sx, new_sy = start_x, start_y
                    if self.scale_drag_axis == "x":
                        new_sx = max(0.05, min(10.0, start_x * math.exp(total_dx * 0.008)))
                    elif self.scale_drag_axis == "y":
                        new_sy = max(0.05, min(10.0, start_y * math.exp(-total_dy * 0.008)))
                    if self.conduit.set_display_mode_scale(e.View.ActiveViewport, new_sx, new_sy):
                        if Rhino.RhinoDoc.ActiveDoc:
                            Rhino.RhinoDoc.ActiveDoc.Views.Redraw()

                self.last_pt = e.ViewportPoint
                e.Cancel = True
                return

            if self.pressed_btn:
                e.Cancel = True
                return

            dx = e.ViewportPoint.X - self.last_pt.X
            dy = e.ViewportPoint.Y - self.last_pt.Y

            if not self.is_dragging:
                if math.hypot(e.ViewportPoint.X - self.down_pt.X, e.ViewportPoint.Y - self.down_pt.Y) > 3.0:
                    self.is_dragging = True

            if self.is_dragging:
                vp = e.View.ActiveViewport
                plane = self.conduit.get_active_plane(vp)
                target = vp.CameraTarget

                if dx != 0:
                    vp.Rotate(-dx * 0.01, plane.ZAxis, target)
                if dy != 0:
                    vp.Rotate(-dy * 0.01, vp.CameraX, target)

                e.View.Redraw()

            self.last_pt = e.ViewportPoint
            e.Cancel = True
            return

        in_compass, hit_axis, btn = self._hit_test(e.View, e.ViewportPoint)
        new_hover_axis = hit_axis["name"] if hit_axis else None
        if (in_compass != self.conduit.is_hovered or
            new_hover_axis != self.conduit.hover_axis or
            btn != self.conduit.hover_btn):
            self.conduit.is_hovered = in_compass
            self.conduit.hover_axis = new_hover_axis
            self.conduit.hover_btn = btn
            e.View.Redraw()

    def OnMouseUp(self, e):
        if not self.is_pressed:
            return

        mouse_btn = self.pressed_mouse_btn
        self.is_pressed = False
        self.pressed_mouse_btn = None
        e.Cancel = True

        if not e.View:
            self.pressed_btn = None
            self.is_dragging = False
            return

        # 1. Handle button clicks and scale_view drag completion
        if self.pressed_btn:
            if self.pressed_btn == "scale_view":
                vp = e.View.ActiveViewport
                if self.is_dragging:
                    cur_sx, cur_sy = self.conduit.get_display_mode_scale(vp)
                    mode_id = vp.DisplayMode.Id if vp.DisplayMode else None
                    if mode_id and (abs(cur_sx - 1.0) > 1e-3 or abs(cur_sy - 1.0) > 1e-3):
                        self.conduit.last_custom_view_scales[mode_id] = (cur_sx, cur_sy)
                else:
                    _, _, btn = self._hit_test(e.View, e.ViewportPoint)
                    if btn == "scale_view":
                        if mouse_btn == Rhino.UI.MouseButton.Right or self.conduit.is_display_mode_scaled(vp):
                            self._reset_view_scale(vp)
                        else:
                            self._apply_quick_view_scale(vp)
                        if Rhino.RhinoDoc.ActiveDoc:
                            Rhino.RhinoDoc.ActiveDoc.Views.Redraw()
                self.pressed_btn = None
                self.is_dragging = False
                self.scale_drag_axis = None
                return

            _, _, btn = self._hit_test(e.View, e.ViewportPoint)
            if btn == self.pressed_btn:
                vp = e.View.ActiveViewport
                if btn == "prev_cp":
                    self._step_cplane_history(vp, -1)
                elif btn == "next_cp":
                    self._step_cplane_history(vp, 1)
                elif btn == "home_view":
                    self._reset_to_home_view(vp)
                elif btn == "plane":
                    self._toggle_cplane_world(vp)
                elif btn == "proj":
                    if vp.IsPerspectiveProjection:
                        vp.ChangeToParallelProjection(True)
                    else:
                        vp.ChangeToPerspectiveProjection(True, 50.0)
                elif btn == "view_cp":
                    self._set_cplane_to_view(vp)
                elif btn == "flip_view":
                    self._flip_view_macro(mouse_btn)
                elif btn == "auto_cp":
                    self.conduit.auto_align_cplane = not self.conduit.auto_align_cplane
                e.View.Redraw()
            self.pressed_btn = None
            return

        # 2. 处理罗盘轴端点点击（含二次点击翻转背面）
        if not self.is_dragging:
            _, hit_axis, _ = self._hit_test(e.View, e.ViewportPoint)
            if hit_axis:
                self._align_camera(e.View, hit_axis)

        self.is_dragging = False

    def _flip_view_macro(self, mouse_btn):
        """左键交替执行水平 180° 翻转，右键交替执行垂直 180° 翻转"""
        if mouse_btn == Rhino.UI.MouseButton.Left:
            cmd = "-RotateView a 180 l" if not self.flip_lr_toggle else "-RotateView a 180 r"
            self.flip_lr_toggle = not self.flip_lr_toggle
        else:
            cmd = "-RotateView a 180 u" if not self.flip_ud_toggle else "-RotateView a 180 d"
            self.flip_ud_toggle = not self.flip_ud_toggle

        Rhino.RhinoApp.RunScript(cmd, False)

    def _step_cplane_history(self, vp, delta):
        """在工作平面历史栈中前进或后退"""
        vp_id = vp.Id
        if vp_id not in self.conduit.cp_history:
            return
        hist = self.conduit.cp_history[vp_id]
        new_idx = self.conduit.cp_index[vp_id] + delta
        if 0 <= new_idx < len(hist):
            self.conduit.cp_index[vp_id] = new_idx
            target_plane = hist[new_idx]
            vp.SetConstructionPlane(target_plane)
            self.conduit.use_cplane = not _planes_equal(target_plane, rg.Plane.WorldXY)

    def _toggle_cplane_world(self, vp):
        """真正切换视口工作平面，并在切到世界平面时记忆原工作平面"""
        if self.conduit.use_cplane:
            self.conduit.saved_cplanes[vp.Id] = vp.ConstructionPlane()
            vp.SetConstructionPlane(rg.Plane.WorldXY)
            self.conduit.use_cplane = False
        else:
            if vp.Id in self.conduit.saved_cplanes:
                vp.SetConstructionPlane(self.conduit.saved_cplanes[vp.Id])
            self.conduit.use_cplane = True

    def _set_cplane_to_view(self, vp):
        """基于当前相机视角创建工作平面（原点在相机目标点）"""
        new_plane = rg.Plane(vp.CameraTarget, vp.CameraX, vp.CameraY)
        vp.SetConstructionPlane(new_plane)
        self.conduit.saved_cplanes[vp.Id] = new_plane
        self.conduit.use_cplane = True

    def _reset_to_home_view(self, vp):
        """Reset to World Perspective view and WorldXY construction plane."""
        self.conduit.set_display_mode_scale(vp, 1.0, 1.0)
        current_cp = vp.ConstructionPlane()
        if not _planes_equal(current_cp, rg.Plane.WorldXY):
            self.conduit.saved_cplanes[vp.Id] = current_cp
        vp.SetConstructionPlane(rg.Plane.WorldXY)
        self.conduit.use_cplane = False
        Rhino.RhinoApp.RunScript("'_SetView _World _Perspective", False)

    def _apply_quick_view_scale(self, vp):
        mode_id = vp.DisplayMode.Id if vp.DisplayMode else None
        sx, sy = self.conduit.last_custom_view_scales.get(mode_id, (0.35, 1.0)) if mode_id else (0.35, 1.0)
        self.conduit.set_display_mode_scale(vp, sx, sy)

    def _reset_view_scale(self, vp):
        self.conduit.set_display_mode_scale(vp, 1.0, 1.0)

    def _align_camera(self, view, axis_item):
        vp = view.ActiveViewport
        target = vp.CameraTarget

        axis_vec = rg.Vector3d(axis_item["vec"])
        axis_vec.Unitize()

        cur_dir = vp.CameraLocation - target
        is_already_aligned = cur_dir.Unitize() and (cur_dir * axis_vec) > 0.99

        # 世界坐标模式下：调用 Rhino 原生 '_SetView _World 命令切换标准视图
        if not self.conduit.use_cplane:
            opposite_map = {
                "X": "-X", "-X": "X",
                "Y": "-Y", "-Y": "Y",
                "Z": "-Z", "-Z": "Z",
            }
            target_axis = opposite_map[axis_item["name"]] if is_already_aligned else axis_item["name"]

            world_view_map = {
                "Z":  "_Top",
                "-Z": "_Bottom",
                "X":  "_Right",
                "-X": "_Left",
                "-Y": "_Front",
                "Y":  "_Back",
            }
            view_opt = world_view_map.get(target_axis)
            if view_opt:
                Rhino.RhinoApp.RunScript(f"'_SetView _World {view_opt}", False)
            return

        # 工作平面模式下：基于当前 CPlane 对齐相机
        plane = self.conduit.get_active_plane(vp)
        dist = vp.CameraLocation.DistanceTo(target)
        if dist < 1e-3:
            dist = 50.0

        if is_already_aligned:
            axis_vec = -axis_vec

        new_cam_loc = target + axis_vec * dist

        if axis_item["name"] in ("Z", "-Z"):
            cam_up = plane.YAxis
        else:
            cam_up = plane.ZAxis

        if abs(cur_dir * cam_up) > 0.98 or abs(axis_vec * vp.CameraUp) > 0.98:
            vp.CameraUp = plane.XAxis

        vp.SetCameraLocations(target, new_cam_loc)
        vp.CameraUp = cam_up

        # 若开启“平面随动”，以原工作平面原点为基准，将工作平面旋转至正对新视角
        if self.conduit.auto_align_cplane:
            new_cp = rg.Plane(plane.Origin, vp.CameraX, vp.CameraY)
            vp.SetConstructionPlane(new_cp)
            self.conduit.saved_cplanes[vp.Id] = new_cp
            self.conduit.use_cplane = True

        view.Redraw()


def toggle_compass():
    if STICKY_KEY in sc.sticky:
        old_conduit, old_mouse = sc.sticky.pop(STICKY_KEY)
        old_conduit.Enabled = False
        old_mouse.Enabled = False
        Rhino.RhinoApp.WriteLine("AliasCompass 导航罗盘已关闭。")
    else:
        conduit = CPlaneCompassConduit()
        mouse = CPlaneCompassMouse(conduit)
        conduit.Enabled = True
        mouse.Enabled = True
        sc.sticky[STICKY_KEY] = (conduit, mouse)
        Rhino.RhinoApp.WriteLine("AliasCompass 导航罗盘已开启。")

    if Rhino.RhinoDoc.ActiveDoc:
        Rhino.RhinoDoc.ActiveDoc.Views.Redraw()

if __name__ == "__main__":
    toggle_compass()