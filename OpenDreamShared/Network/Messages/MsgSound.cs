using System;
using System.Numerics;
using Lidgren.Network;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace OpenDreamShared.Network.Messages {
    public sealed class MsgSound : NetMessage {
        public enum FormatType : byte {
            Ogg,
            Wav
        }

        public override MsgGroups MsgGroup => MsgGroups.EntityEvent;

        public SoundData SoundData;
        public int? ResourceId;
        public FormatType? Format; // TODO: This should probably be sent along with the sound resource instead somehow

        /// <summary>
        /// Where the sound comes from, if it's a 3D sound. Null for music and interface sounds, which play in the middle of
        /// the player's head.
        /// </summary>
        public SoundPosition? Position;
        //TODO: Frequency and friends

        public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer) {
            SoundData = new SoundData(buffer);

            if (buffer.ReadBoolean()) {
                ResourceId = buffer.ReadInt32();
                Format = (FormatType)buffer.ReadByte();
            }

            Position = buffer.ReadBoolean() ? new SoundPosition(buffer) : null;
        }

        public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer) {
            SoundData.WriteToBuffer(buffer);

            buffer.Write(ResourceId != null);
            if (ResourceId != null) {
                buffer.Write(ResourceId.Value);

                if (Format == null)
                    throw new InvalidOperationException("Format cannot be null if there is a resource");
                buffer.Write((byte)Format);
            }

            buffer.Write(Position != null);
            Position?.WriteToBuffer(buffer);
        }
    }

    /// <summary>
    /// Where a 3D sound is: a /sound's x, y, z, falloff, atom and transform vars
    /// </summary>
    public struct SoundPosition {
        /// <summary>
        /// The x, y and z vars: how far the sound is to the right of the player, above their head and ahead of them, in tiles
        /// </summary>
        public Vector3 Offset;

        /// <summary>
        /// The falloff var: how far away the sound stays at full volume, in tiles
        /// </summary>
        public float Falloff = 1f;

        /// <summary>
        /// The atom var, if it's a movable. The sound moves with it.
        /// </summary>
        public NetEntity? AtomEntity;

        /// <summary>
        /// The atom var, if it's a turf: its x, y and z
        /// </summary>
        public (int X, int Y, int Z)? AtomTurf;

        /// <summary>
        /// The transform var, which turns where the atom is (in tiles, from the center of the player's view) into 3D
        /// coordinates: <c>x * TransformX + y * TransformY + TransformOffset</c> is added to <see cref="Offset"/>. Its rows are
        /// BYOND's list(xx,xy,xz, yx,yy,yz, cx,cy,cz).
        /// </summary>
        public Vector3 TransformX = Vector3.UnitX, TransformY = Vector3.UnitY, TransformOffset = Vector3.Zero;

        public SoundPosition() { }

        public SoundPosition(NetIncomingMessage buffer) {
            Offset = ReadVector3(buffer);
            Falloff = buffer.ReadFloat();

            switch (buffer.ReadByte()) {
                case AtomIsEntity:
                    AtomEntity = new NetEntity(buffer.ReadInt32());
                    break;
                case AtomIsTurf:
                    AtomTurf = (buffer.ReadInt32(), buffer.ReadInt32(), buffer.ReadInt32());
                    break;
            }

            if (AtomEntity != null || AtomTurf != null) {
                TransformX = ReadVector3(buffer);
                TransformY = ReadVector3(buffer);
                TransformOffset = ReadVector3(buffer);
            }
        }

        public void WriteToBuffer(NetOutgoingMessage buffer) {
            WriteVector3(buffer, Offset);
            buffer.Write(Falloff);

            if (AtomEntity is { } entity) {
                buffer.Write(AtomIsEntity);
                buffer.Write(entity.Id);
            } else if (AtomTurf is { } turf) {
                buffer.Write(AtomIsTurf);
                buffer.Write(turf.X);
                buffer.Write(turf.Y);
                buffer.Write(turf.Z);
            } else {
                buffer.Write(NoAtom);
            }

            if (AtomEntity != null || AtomTurf != null) {
                WriteVector3(buffer, TransformX);
                WriteVector3(buffer, TransformY);
                WriteVector3(buffer, TransformOffset);
            }
        }

        private const byte NoAtom = 0, AtomIsEntity = 1, AtomIsTurf = 2;

        private static Vector3 ReadVector3(NetIncomingMessage buffer) {
            return new Vector3(buffer.ReadFloat(), buffer.ReadFloat(), buffer.ReadFloat());
        }

        private static void WriteVector3(NetOutgoingMessage buffer, Vector3 vector) {
            buffer.Write(vector.X);
            buffer.Write(vector.Y);
            buffer.Write(vector.Z);
        }
    }

    public struct SoundData {
        /// <summary>
        /// The DreamSoundChannel channel (out of 1024) that the sound is set to play on
        /// </summary>
        public ushort Channel;

        /// <summary>
        /// Volume as a percentage
        /// </summary>
        public ushort Volume;

        /// <summary>
        /// Current playback position in seconds
        /// </summary>
        public float Offset;

        /// <summary>
        /// Total playtime of the song in seconds, adjusted for frequency
        /// TODO: adjust for freq
        /// </summary>
        public float Length;

        /// <summary>
        /// Set to 0 to not repeat, 1 to repeat indefinitely, or 2 to repeat forwards and backwards
        /// TODO: Implement repeat=2
        /// </summary>
        public byte Repeat;

        /// <summary>
        /// Filepath to the resource, if present
        /// </summary>
        public string File = string.Empty;

        public SoundData(NetIncomingMessage buffer) {
            ReadFromBuffer(buffer);
        }

        private void ReadFromBuffer(NetIncomingMessage buffer) {
            Channel = buffer.ReadUInt16();
            Volume = buffer.ReadUInt16();
            Offset = buffer.ReadFloat();
            Length = buffer.ReadFloat();
            Repeat = buffer.ReadByte();
            File = buffer.ReadString();
        }

        public void WriteToBuffer(NetOutgoingMessage buffer) {
            buffer.Write(Channel);
            buffer.Write(Volume);
            buffer.Write(Offset);
            buffer.Write(Length);
            buffer.Write(Repeat);
            buffer.Write(File);
        }
    }
}
