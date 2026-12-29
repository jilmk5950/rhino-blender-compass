using Rhino;
using Rhino.PlugIns;

namespace BlenderCompass
{
    public sealed class BlenderCompassPlugIn : PlugIn
    {
        private CPlaneCompassConduit _conduit;
        private CPlaneCompassMouse _mouse;

        public BlenderCompassPlugIn()
        {
            Instance = this;
        }

        public static BlenderCompassPlugIn Instance { get; private set; }

        public bool IsCompassEnabled => _conduit != null && _conduit.Enabled;

        public void ToggleCompass()
        {
            if (_conduit != null)
            {
                DisableCompass();
                RhinoApp.WriteLine("AliasCompass 导航罗盘已关闭。");
            }
            else
            {
                _conduit = new CPlaneCompassConduit();
                _mouse = new CPlaneCompassMouse(_conduit);
                _conduit.Enabled = true;
                _mouse.Enabled = true;
                RhinoApp.WriteLine("AliasCompass 导航罗盘已开启。");
            }

            RhinoDoc.ActiveDoc?.Views?.Redraw();
        }

        private void DisableCompass()
        {
            if (_conduit != null)
            {
                _conduit.Enabled = false;
                _conduit = null;
            }

            if (_mouse != null)
            {
                _mouse.Enabled = false;
                _mouse = null;
            }
        }

        protected override void OnShutdown()
        {
            _conduit?.RestoreAllModifiedDisplayModes();
            DisableCompass();
            base.OnShutdown();
        }
    }
}
