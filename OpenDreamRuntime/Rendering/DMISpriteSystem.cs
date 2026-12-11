using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Shared.GameStates;

namespace OpenDreamRuntime.Rendering;

public sealed partial class DMISpriteSystem : EntitySystem {
    [Dependency] private ServerAppearanceSystem _appearance = default!;
    [Dependency] private ServerDreamLightsSystem _lights = default!;

    /// <summary>Sprites given a new appearance since the last <see cref="RegisterChangedAppearances"/></summary>
    private readonly HashSet<Entity<DMISpriteComponent>> _changedSprites = new();

    public override void Initialize() {
        SubscribeLocalEvent<DMISpriteComponent, ComponentGetState>(GetComponentState);
    }

    private void GetComponentState(EntityUid uid, DMISpriteComponent component, ref ComponentGetState args) {
        uint? appearanceId = (component.Appearance != null)
            ? _appearance.AddAppearance(component.Appearance).MustGetId()
            : null;

        args.State = new SharedDMISpriteComponent.DMISpriteComponentState(appearanceId, component.ScreenLocation);
    }

    public void SetSpriteAppearance(Entity<DMISpriteComponent> ent, MutableAppearance appearance, bool dirty = true) {
        DMISpriteComponent component = ent.Comp;
        var oldAppearance = component.Appearance;
        // An equal appearance that's already registered, or a new one that gets registered once it's needed
        component.Appearance = _appearance.AddAppearance(appearance, registerAppearance: false);
        _lights.MovableChanged(ent, oldAppearance, component.Appearance);
        if(dirty) {
            Dirty(ent, component);
            _changedSprites.Add(ent);
        }
    }

    /// <summary>
    /// Registers the appearances that sprites ended up with since the last call, which queues the new ones to be sent to clients.
    /// </summary>
    /// <remarks>
    /// Appearances otherwise only get registered when the sprite's state is sent, which is too late to send them that same tick.
    /// Clients would then show the change a tick after it happened: a mob's new glide_size would only apply after its move began.
    /// Only the final appearance of the tick is registered, not every step DM code took to get there.
    /// </remarks>
    public void RegisterChangedAppearances() {
        foreach (var ent in _changedSprites) {
            if (ent.Comp.Deleted || ent.Comp.Appearance == null)
                continue;

            _appearance.AddAppearance(ent.Comp.Appearance);
        }

        _changedSprites.Clear();
    }

    public void SetSpriteScreenLocation(Entity<DMISpriteComponent> ent, ScreenLocation screenLocation) {
        DMISpriteComponent component = ent.Comp;
        component.ScreenLocation = screenLocation;
        Dirty(ent, component);
    }
}
