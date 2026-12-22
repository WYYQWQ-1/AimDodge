using Fika.Core.Networking.LiteNetLib.Utils;
using UnityEngine;

namespace AimDodge;

internal struct AimDodgePacket : INetSerializable
{
    internal const byte ProtocolVersion = 2;
    internal const byte KindHello = 0;
    internal const byte KindAck = 1;
    internal const byte KindIntent = 2;
    internal const byte KindEvent = 3;
    internal const byte KindResult = 4;

    internal const byte CapPrediction = 1;

    internal const byte FlagAccepted = 1;
    internal const byte FlagContested = 2;
    internal const byte FlagHostActive = 4;

    public byte Version;
    public byte Kind;
    public byte DodgeKindValue;
    public sbyte TiltDir;
    public sbyte LeanDir;
    public byte Flags;
    public byte Caps;
    public int BotNetId;
    public int Seq;
    public float FireSeconds;
    public Vector3 Origin;
    public float RotX;
    public float RotY;
    public float RotZ;
    public float RotW;
    public float Proj00;
    public float Proj11;
    public float YawSpeed;
    public float ShotPosX;
    public float ShotPosY;
    public float ShotPosZ;
    public float ShotDirX;
    public float ShotDirY;
    public float ShotDirZ;

    public void Serialize(NetDataWriter writer)
    {
        writer.Put(Version);
        writer.Put(Kind);
        writer.Put(DodgeKindValue);
        writer.Put(TiltDir);
        writer.Put(LeanDir);
        writer.Put(Flags);
        writer.Put(Caps);
        writer.Put(BotNetId);
        writer.Put(Seq);
        writer.Put(FireSeconds);
        writer.Put(Origin.x);
        writer.Put(Origin.y);
        writer.Put(Origin.z);
        writer.Put(RotX);
        writer.Put(RotY);
        writer.Put(RotZ);
        writer.Put(RotW);
        writer.Put(Proj00);
        writer.Put(Proj11);
        writer.Put(YawSpeed);
        writer.Put(ShotPosX);
        writer.Put(ShotPosY);
        writer.Put(ShotPosZ);
        writer.Put(ShotDirX);
        writer.Put(ShotDirY);
        writer.Put(ShotDirZ);
    }

    public void Deserialize(NetDataReader reader)
    {
        Version = reader.GetByte();
        Kind = reader.GetByte();
        DodgeKindValue = reader.GetByte();
        TiltDir = reader.GetSByte();
        LeanDir = reader.GetSByte();
        Flags = reader.GetByte();
        Caps = reader.GetByte();
        BotNetId = reader.GetInt();
        Seq = reader.GetInt();
        FireSeconds = reader.GetFloat();
        Origin = new Vector3(reader.GetFloat(), reader.GetFloat(), reader.GetFloat());
        RotX = reader.GetFloat();
        RotY = reader.GetFloat();
        RotZ = reader.GetFloat();
        RotW = reader.GetFloat();
        Proj00 = reader.GetFloat();
        Proj11 = reader.GetFloat();
        YawSpeed = reader.GetFloat();
        ShotPosX = reader.GetFloat();
        ShotPosY = reader.GetFloat();
        ShotPosZ = reader.GetFloat();
        ShotDirX = reader.GetFloat();
        ShotDirY = reader.GetFloat();
        ShotDirZ = reader.GetFloat();
    }
}
