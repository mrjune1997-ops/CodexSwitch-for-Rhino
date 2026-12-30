using System.Runtime.InteropServices;
using Rhino;
using Rhino.Commands;
using Rhino.PlugIns;

[assembly: PlugInDescription(DescriptionType.Organization, "CodexSwitch")]

namespace CodexSwitch;

[Guid("6ceaa2eb-dabe-41fe-89e6-2dcb4f536180")]
public sealed class CodexSwitchPlugin : PlugIn
{
    public static CodexSwitchPlugin? Instance { get; private set; }

    public CodexSwitchPlugin()
    {
        Instance = this;
    }
}

public sealed class CodexSwitchCommand : Command
{
    public override string EnglishName => "CodexSwitch";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        SwitchForm.ShowSingleton();
        return Result.Success;
    }
}
