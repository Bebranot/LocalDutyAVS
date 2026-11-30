// SPDX-FileCopyrightText: 2025 LocalDuty <https://github.com/Bebranot/LocalDuty_Reserve>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Enums;
using Robust.Client.Graphics;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Client._Duty.Drugs;

/// <summary>
/// Экранный эффект веществ. Сам ничего не считает: униформы готовит
/// <see cref="DutyDrugOverlaySystem"/>, здесь только отрисовка, когда эффект заметен.
/// </summary>
public sealed partial class DutyDrugOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> Shader = "DutyDrugVision";

    [Dependency] private IEntityManager _entMan = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private ISharedPlayerManager _player = default!;

    public override bool RequestScreenTexture => true;
    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    private readonly ShaderInstance _shader;

    public bool Active;
    public float Saturation = 1f;
    public float Contrast = 1f;
    public float Highlight;
    public float Warmth;
    public float Vignette;
    public float Tunnel;
    public float EdgeBlur;
    public float Warp;
    public float Wobble;
    public float HueShift;
    public float Chroma;
    public float Ghost;
    public float Fade;

    public DutyDrugOverlay()
    {
        IoCManager.InjectDependencies(this);
        _shader = _proto.Index(Shader).InstanceUnique();
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (!Active)
            return false;

        if (!_entMan.TryGetComponent(_player.LocalEntity, out EyeComponent? eye))
            return false;

        return args.Viewport.Eye == eye.Eye;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null)
            return;

        _shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        _shader.SetParameter("saturation", Saturation);
        _shader.SetParameter("contrast", Contrast);
        _shader.SetParameter("highlight", Highlight);
        _shader.SetParameter("warmth", Warmth);
        _shader.SetParameter("vignette", Vignette);
        _shader.SetParameter("tunnel", Tunnel);
        _shader.SetParameter("edgeBlur", EdgeBlur);
        _shader.SetParameter("warp", Warp);
        _shader.SetParameter("wobble", Wobble);
        _shader.SetParameter("hueShift", HueShift);
        _shader.SetParameter("chroma", Chroma);
        _shader.SetParameter("ghost", Ghost);
        _shader.SetParameter("fade", Fade);

        var handle = args.WorldHandle;
        handle.UseShader(_shader);
        handle.DrawRect(args.WorldBounds, Color.White);
        handle.UseShader(null);
    }
}
