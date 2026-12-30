using System;
using Rhino;
using Rhino.Commands;
using Rhino.Display;
using Rhino.PlugIns;

namespace BlenderCompass
{
    public sealed class BlenderCompassPlugIn : PlugIn
    {
        private CPlaneCompassConduit _conduit;
        private CPlaneCompassMouse _mouse;
        private bool _endCommandSubscribed;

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
                if (!_endCommandSubscribed)
                {
                    Command.EndCommand += OnEndCommand;
                    _endCommandSubscribed = true;
                }
                RhinoApp.WriteLine("AliasCompass 导航罗盘已开启。");
            }

            RhinoDoc.ActiveDoc?.Views?.Redraw();
        }

        private static bool IsSetCPlaneCommand(string englishName)
        {
            if (string.IsNullOrEmpty(englishName))
                return false;

            return englishName.IndexOf("CPlane", StringComparison.OrdinalIgnoreCase) >= 0
                || string.Equals(englishName, "MPlane", StringComparison.OrdinalIgnoreCase);
        }

        private void OnEndCommand(object sender, CommandEventArgs e)
        {
            if (_conduit == null || !_conduit.Enabled || e.CommandResult != Result.Success)
                return;

            if (!IsSetCPlaneCommand(e.CommandEnglishName))
                return;

            RhinoDoc doc = e.Document ?? RhinoDoc.ActiveDoc;
            RhinoView activeView = doc?.Views?.ActiveView;
            if (activeView?.ActiveViewport == null)
                return;

            _conduit.ActivateCPlaneMode(activeView.ActiveViewport);
            activeView.Redraw();
        }

        private void DisableCompass()
        {
            if (_endCommandSubscribed)
            {
                Command.EndCommand -= OnEndCommand;
                _endCommandSubscribed = false;
            }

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
