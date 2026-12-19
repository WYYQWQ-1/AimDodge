using Fika.Core.Networking.LiteNetLib.Utils;
using UnityEngine;

namespace AimDodge;

internal struct AimCameraPacket : INetSerializable
{
    internal const byte ProtocolVersion = 1;
    internal const byte KindHello = 0;
    internal const byte KindAck = 1;
    internal const byte KindCamera = 2;

    public byte Version;
    public byte Kind;
    public Vector3 Origin;
    public float RotX;
    public float RotY;
    public float RotZ;
    public float RotW;
    public float Proj00;
    public float Proj11;
    public float YawSpeed;

    public void Serialize(NetDataWriter writer)
    {
        writer.Put(Version);
        writer.Put(Kind);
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
    }

    public void Deserialize(NetDataReader reader)
    {
        Version = reader.GetByte();
        Kind = reader.GetByte();
        Origin = new Vector3(reader.GetFloat(), reader.GetFloat(), reader.GetFloat());
        RotX = reader.GetFloat();
        RotY = reader.GetFloat();
        RotZ = reader.GetFloat();
        RotW = reader.GetFloat();
        Proj00 = reader.GetFloat();
        Proj11 = reader.GetFloat();
        YawSpeed = reader.GetFloat();
    }
}
