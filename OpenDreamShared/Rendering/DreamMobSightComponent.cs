using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;
using System;
using Robust.Shared.GameStates;

namespace OpenDreamShared.Rendering {
    [RegisterComponent]
    [NetworkedComponent]
    public sealed partial class DreamMobSightComponent : Component {
        //this would be a good place for:
        //see_infrared

        public sbyte SeeInvisibility;
        public SightFlags Sight;

        /// <summary>
        /// The mob's see_in_dark: it sees unlit tiles as if it were a light of this luminosity
        /// </summary>
        public int SeeInDark;
    }

    [Serializable, NetSerializable]
    internal sealed class DreamMobSightComponentState : ComponentState {
        public readonly sbyte SeeInvisibility;
        public readonly SightFlags Sight;
        public readonly int SeeInDark;

        public DreamMobSightComponentState(sbyte seeInvisibility, SightFlags sight, int seeInDark) {
            SeeInvisibility = seeInvisibility;
            Sight = sight;
            SeeInDark = seeInDark;
        }
    }
}
