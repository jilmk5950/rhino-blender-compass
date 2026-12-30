# Rhino Blender Compass

面向 Rhino 8 / Rhino 9 的视口导航罗盘插件与 Python 3 脚本，结合了 Blender 风格的 3D 坐标轴导航与 Alias 风格的工作平面（CPlane）及视图压缩（非等比缩放）控制。

> A Blender/Alias-inspired viewport navigation compass for Rhino 8 and Rhino 9, featuring Construction Plane (CPlane) history & alignment controls and non-proportional view compression.

## 核心功能

罗盘默认绘制在当前活动视口的右上角，提供以下交互功能：

### 1. 3D 坐标轴导航罗盘
- **左键拖拽罗盘区域**：围绕相机目标点自由旋转视角（水平绕当前参考平面 Z 轴，垂直绕相机 X 轴）。
- **左键点击轴端点（`X` / `Y` / `Z` / `-X` / `-Y` / `-Z`）**：将视角快速对齐到对应轴向；**再次点击当前已对齐的轴**可切换至反面视角（例如 `Z` ↔ `-Z`）。
  - 在 **World** 模式下，调用 Rhino 原生 `'_SetView _World` 切换标准正交视图（Top / Bottom / Right / Left / Front / Back）。
  - 在 **CPlane** 模式下，基于当前工作平面坐标系对齐相机；若开启「平面随动」，会同步将工作平面绕原点旋转至正对新视角。

### 2. 顶部与角落快捷图标
| 控件 | 操作 | 功能说明 |
| --- | --- | --- |
| `<` / `>`（罗盘顶部左右） | 左键点击 | 在当前视口的 **CPlane 历史栈**中后退 / 前进（自动监听变化，每视口独立记录最多 10 个状态） |
| `Home`（罗盘左下角） | 左键点击 | 重置视图缩放为 `1.00 × 1.00`，记忆当前自定义 CPlane，将工作平面恢复为 `WorldXY` 并切换至世界透视视图 |
| 保存工作平面（罗盘右下角） | 左键 / 右键点击 | **左键**：将当前视口工作平面自动递增命名（`CPlane 01`、`CPlane 02`…）并保存至文档的「已命名工作平面」；**右键**：运行 `_NamedCPlane` 打开已命名工作平面面板 |

### 3. 底部功能按钮
| 按钮 | 操作 | 功能说明 |
| --- | --- | --- |
| `CPlane` / `World` | 左键点击 | 在自定义工作平面与 `WorldXY` 间切换；切至 `World` 时自动按视口记忆原 CPlane，切回时自动还原。运行 Rhino 工作平面命令（`CPlane`、`NamedCPlane`、`MPlane` 等）或外部设置非世界工作平面时，会自动切换至 `CPlane` 模式 |
| `透视` / `平行` | 左键点击 | 切换当前视口的透视投影（50mm 镜头）与平行投影 |
| `视图建平面` | 左键点击 | 以当前相机目标点为原点、相机 `X/Y` 轴为方向创建新的工作平面 |
| `反转视图` | 左键 / 右键点击 | **左键**：水平 180° 翻转视图（交替左/右）；**右键**：垂直 180° 翻转视图（交替上/下） |
| `平面随动:开` / `关` | 左键点击 | 控制在 `CPlane` 模式下点击轴端点切换视图时，是否同步旋转工作平面以正对当前视角 |
| `压缩视图` / `恢复 Sx×Sy` | 左键点击 / 左键拖拽 / 右键点击 | 非等比视图缩放（常用于曲面顺滑度与曲率检查）：<br>• **未缩放时左键点击**：快速应用缩放（默认 `0.35 × 1.0`，或复用当前显示模式上次自定义比例）<br>• **左键水平/垂直拖拽**：沿初始拖拽方向实时连续调节水平或垂直缩放比例（范围 `0.05`–`10.0`）并自动记忆<br>• **已缩放时左键点击或任意时候右键点击**：一键恢复 `1.00 × 1.00` |

## 安装与使用

本项目提供**原生 C# 插件**与**独立 Python 3 脚本**两种使用方式，功能保持同步：

### 方式一：安装 C# 插件（推荐）
1. 下载仓库根目录预编译的 `BlenderCompass.rhp`（基于 `net48` 构建，适用于 Rhino 8 Windows；Rhino 9 `.NET Core` 环境可按下方说明自行编译 `net8.0-windows` 版本）。
2. 将 `BlenderCompass.rhp` 直接拖入 Rhino 窗口，或通过 `PlugInManager`（插件管理器）加载。
3. 在 Rhino 命令行输入 `BlenderCompass` 即可开启或关闭导航罗盘。

### 方式二：运行 Python 3 脚本
1. 在 Rhino 8 / Rhino 9 中打开 `ScriptEditor`。
2. 加载并运行根目录的 `blender compass.py`（脚本头部声明 `#! python 3`）。
3. 首次运行开启罗盘，再次运行关闭罗盘。

## 从源码编译

### 环境要求
- .NET SDK（支持多目标 `net48` 与 `net8.0-windows`）
- Rhino 8（默认引用 `C:\Program Files\Rhino 8\System\RhinoCommon.dll`）
- Rhino 9（默认引用 `C:\Program Files\Rhino 9\System\netcore\RhinoCommon.dll`）

### 编译命令

```powershell
# 同时编译 Rhino 8 (net48) 与 Rhino 9 (net8.0-windows)
dotnet build BlenderCompassPlugin/BlenderCompass.csproj -c Release

# 仅编译 Rhino 8 版本
dotnet build BlenderCompassPlugin/BlenderCompass.csproj -c Release -f net48

# 仅编译 Rhino 9 版本
dotnet build BlenderCompassPlugin/BlenderCompass.csproj -c Release -f net8.0-windows
```

如果 Rhino 未安装在默认目录，可通过 MSBuild 属性指定路径：

```powershell
dotnet build BlenderCompassPlugin/BlenderCompass.csproj -c Release -f net48 -p:Rhino8SystemDir="D:\Rhino 8\System"
dotnet build BlenderCompassPlugin/BlenderCompass.csproj -c Release -f net8.0-windows -p:Rhino9NetCoreDir="D:\Rhino 9\System\netcore"
```

编译产物位于 `BlenderCompassPlugin/bin/Release/<target-framework>/BlenderCompass.rhp`。

## 项目结构

```text
.
├── BlenderCompass.rhp                     # 预编译 Rhino 插件（net48）
├── blender compass.py                     # 独立 Python 3 版本脚本
└── BlenderCompassPlugin/                  # C# Rhino 插件源码
    ├── BlenderCompass.csproj              # 多目标工程配置（net48 / net8.0-windows）
    ├── BlenderCompassPlugIn.cs            # 插件入口、生命周期与退出时显示模式还原
    ├── BlenderCompassCommand.cs           # Rhino 命令定义（BlenderCompass）
    ├── CPlaneCompassConduit.cs            # DisplayConduit 绘制与 CPlane 历史/缩放状态管理
    ├── CPlaneCompassMouse.cs              # MouseCallback 鼠标命中测试与交互逻辑
    └── Properties/
        └── AssemblyInfo.cs                # 插件元数据与 GUID
```

## 注意事项

- **压缩视图作用域**：该功能通过调整当前视口所属显示模式的 `HorizontalViewportScale` / `VerticalViewportScale` 实现，因此会同时影响使用同一显示模式的其他视口。
- **退出自动还原**：C# 插件在 Rhino 关闭时（`OnShutdown`）会自动将所有被修改过的显示模式缩放恢复为 `1.0 × 1.0`。使用 Python 脚本版本时，建议在关闭前点击按钮将视图比例恢复为 `1.00 × 1.00`。
