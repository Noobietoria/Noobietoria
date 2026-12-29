using System;
using Godot;

namespace Noobietoria.Game;

/// <summary>
/// Giao thức mạng dùng chung. Client và server đều gắn node này tại /root/Net nên RPC khớp đường dẫn.
/// </summary>
public partial class Net : Node
{
    public const int Channels = 2, MaxChat = 160;
    public const float SendRate = 1f / 15;

    // server -> client
    public event Action<string, string>? Welcomed;                          // tên game, JSON thế giới ("" = game tĩnh)
    public event Action<int, string, string, string>? Joined;      // id, tên, màu da, JSON avatar
    public event Action<int>? Left;
    public event Action<int, Vector3, float, string, string>? Moved; // id, vị trí, hướng, mode, emote
    public event Action<Vector3>? Corrected;
    public event Action<string, string>? Chatted;
    // client -> server
    public event Action<int, Vector3, float, string, string>? InputReceived;
    public event Action<int, string>? ChatReceived;
    public event Action<int>? RespawnReceived;

    public static Net Attach(SceneTree tree, SceneMultiplayer multiplayer)
    {
        var net = new Net { Name = "Net" };
        tree.Root.AddChild(net);
        tree.SetMultiplayer(multiplayer);
        return net;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void Welcome(string gameId, string world) => Welcomed?.Invoke(gameId, world);

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void PlayerJoined(int id, string name, string skin, string avatar) => Joined?.Invoke(id, name, skin, avatar);

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void PlayerLeft(int id) => Left?.Invoke(id);

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered, TransferChannel = 1)]
    public void PlayerState(int id, Vector3 position, float yaw, string mode, string emote) =>
        Moved?.Invoke(id, position, yaw, mode, emote);

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void Correct(Vector3 position) => Corrected?.Invoke(position);

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void Chat(string name, string text) => Chatted?.Invoke(name, text);

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered, TransferChannel = 1)]
    public void Input(Vector3 position, float yaw, string mode, string emote) =>
        InputReceived?.Invoke(Multiplayer.GetRemoteSenderId(), position, yaw, mode, emote);

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void Say(string text) => ChatReceived?.Invoke(Multiplayer.GetRemoteSenderId(), text);

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    public void RequestRespawn() => RespawnReceived?.Invoke(Multiplayer.GetRemoteSenderId());
}
