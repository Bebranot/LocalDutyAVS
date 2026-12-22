using System.Threading;
using System.Threading.Tasks;
using Content.Packaging;
using Content.Shared.CCVar; // _Duty
using Robust.Shared.Configuration; // _Duty
using Robust.Packaging;
using Robust.Packaging.AssetProcessing;
using Robust.Server.ServerStatus;

namespace Content.Server.Acz;

public sealed class ContentMagicAczProvider : IMagicAczProvider
{
    private readonly IDependencyCollection _deps;

    public ContentMagicAczProvider(IDependencyCollection deps)
    {
        _deps = deps;
    }

    public async Task Package(AssetPass pass, IPackageLogger logger, CancellationToken cancel)
    {
        var contentDir = DefaultMagicAczProvider.FindContentRootPath(_deps);

        // _Duty: PDB в ACZ — по cvar duty.acz_strip_pdb.
        var stripPdb = _deps.Resolve<IConfigurationManager>().GetCVar(DutyCCVars.AczStripPdb);
        await ClientPackaging.WriteResources(contentDir, pass, logger, cancel, stripPdb);
    }
}
