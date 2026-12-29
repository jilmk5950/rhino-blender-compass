using System.Reflection;
using System.Runtime.InteropServices;
using Rhino.PlugIns;

// Plug-in Description Attributes - all of these are optional,
// but recommended by Rhino for PlugInManager metadata.
[assembly: PlugInDescription(DescriptionType.Address, "")]
[assembly: PlugInDescription(DescriptionType.Country, "")]
[assembly: PlugInDescription(DescriptionType.Email, "")]
[assembly: PlugInDescription(DescriptionType.Phone, "")]
[assembly: PlugInDescription(DescriptionType.Fax, "")]
[assembly: PlugInDescription(DescriptionType.Organization, "BlenderCompass")]
[assembly: PlugInDescription(DescriptionType.UpdateUrl, "")]
[assembly: PlugInDescription(DescriptionType.WebSite, "")]

[assembly: AssemblyTitle("BlenderCompass")]
[assembly: AssemblyDescription("Viewport navigation compass with CPlane controls for Rhino 8 and Rhino 9.")]
[assembly: AssemblyConfiguration("")]
[assembly: AssemblyCompany("BlenderCompass")]
[assembly: AssemblyProduct("BlenderCompass")]
[assembly: AssemblyCopyright("Copyright © 2026")]
[assembly: AssemblyTrademark("")]
[assembly: AssemblyCulture("")]

[assembly: ComVisible(false)]

// Unique Plug-in ID (required by Rhino)
[assembly: Guid("9e6b4f3d-8a2c-4d5e-91b7-3c5f8a2e6d14")]

[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
