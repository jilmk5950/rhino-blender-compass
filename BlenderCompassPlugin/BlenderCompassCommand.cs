using Rhino;
using Rhino.Commands;

namespace BlenderCompass
{
    public sealed class BlenderCompassCommand : Command
    {
        public BlenderCompassCommand()
        {
            Instance = this;
        }

        public static BlenderCompassCommand Instance { get; private set; }

        public override string EnglishName => "BlenderCompass";

        protected override Result RunCommand(RhinoDoc doc, RunMode mode)
        {
            BlenderCompassPlugIn.Instance.ToggleCompass();
            return Result.Success;
        }
    }
}
