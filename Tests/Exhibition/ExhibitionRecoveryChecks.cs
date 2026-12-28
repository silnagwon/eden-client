#if UNITY_EDITOR
// 검사 복사본에서 -executeMethod ExhibitionRecoveryChecks.Run 으로 실행한다.
using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using Eden;
using Eden.Exhibition;
using Eden.Network;
using Eden.Network.Protocol;
using Eden.Room;
using MemoryPack;
using UnityEditor;
using UnityEngine;

public static class ExhibitionRecoveryChecks
{
    public static void Run()
    {
        EditorSettings.enterPlayModeOptionsEnabled = false;
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/CreateRoomScene.unity");
        SessionState.SetBool("Eden.ExpoRecovery", true);
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void Register()
    {
        EditorApplication.playModeStateChanged += mode =>
        {
            if (mode != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool("Eden.ExpoRecovery", false)) return;
            SessionState.EraseBool("Eden.ExpoRecovery");
            Check();
        };
    }

    static async Task Until(Func<bool> ready)
    {
        var end = DateTime.UtcNow.AddSeconds(10);
        while (!ready())
        {
            if (DateTime.UtcNow >= end) throw new TimeoutException();
            await Task.Delay(15);
        }
    }

    static async Task Expect(TcpClient peer, RequestIds id)
    {
        await Until(() => peer.Available >= 5);
        var stream = peer.GetStream();
        int size = stream.ReadByte() + 256 * stream.ReadByte();
        int actual = stream.ReadByte() + 256 * stream.ReadByte();
        stream.ReadByte();
        if (actual != (int)id) throw new Exception($"기대 {id}, 수신 {actual}");
        await Until(() => peer.Available >= size - 5);
        for (int i = 5; i < size; i++) stream.ReadByte();
    }

    static void Send<T>(TcpClient peer, ResponseIds id, T packet)
    {
        byte[] body = MemoryPackSerializer.Serialize(packet);
        byte[] frame = new byte[body.Length + PacketHeader.Size];
        PacketHeader.Write(frame, (ushort)id, id == ResponseIds.SynchronizeState ? PacketTarget.InGame : PacketTarget.OutGame);
        body.CopyTo(frame, PacketHeader.Size);
        peer.GetStream().Write(frame, 0, frame.Length);
    }

    static async void Check()
    {
        int code = 1;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        string before = PlayerProfile.Nickname;
        try
        {
            listener.Start();
            var client = RoomClient.Instance;
            var manager = client.GetComponent<ExhibitionBotManager>();
            var network = client.GetComponent<NetworkManager>();
            var server = ScriptableObject.CreateInstance<ServerConfig>();
            JsonUtility.FromJsonOverwrite("{\"_port\":" + ((IPEndPoint)listener.LocalEndpoint).Port + "}", server);
            typeof(NetworkManager).GetField("_server", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(network, server);
            JsonUtility.FromJsonOverwrite("{\"_enableExhibitionMode\":true,\"_joinDelaySeconds\":0}", manager.Config);
            PlayerProfile.Nickname = "ReconnectQA";
            var state = new RoomStateNotification
            {
                roomId = 27, roomName = "복귀", maxPlayers = 6, ownerId = 42,
                specialRole = new SpecialRole { mafiaCount = 1, doctorCount = 1, policeCount = 1 },
                members = new[] { new RoomMemberInfo { playerId = 42, nickname = PlayerProfile.Nickname, colorId = 1, faceId = 1 } }
            };
            var creation = client.CreateRoomAsync(new CreateRoomRequest
            {
                roomName = state.roomName, maxPlayers = 6, specialRole = state.specialRole
            });
            await Until(listener.Pending);
            using var host = listener.AcceptTcpClient();
            var ticket = new ResumeSessionResponse { ticket = new byte[32], playerId = 42 };
            await Expect(host, RequestIds.ResumeSession);
            Send(host, ResponseIds.ResumeSession, ticket);
            await Expect(host, RequestIds.SetNickname);
            Send(host, ResponseIds.SetNickname, new SetNicknameResponse { playerId = 42 });
            await Expect(host, RequestIds.CustomizeCharacter);
            Send(host, ResponseIds.CustomizeCharacter, new CustomizeCharacterResponse());
            await Expect(host, RequestIds.CreateRoom);
            Send(host, ResponseIds.CreateRoom, new CreateRoomResponse { roomId = 27 });
            Send(host, ResponseIds.RoomState, state);
            if (await creation != Result.Ok) throw new Exception("방 생성 실패");
            await Until(listener.Pending);
            using var bot = listener.AcceptTcpClient();
            await Expect(bot, RequestIds.SetNickname);
            int pid = manager.ProcessId.Value;
            host.Close();
            await Until(() => network.IsReconnecting);
            await Until(listener.Pending);
            using var restored = listener.AcceptTcpClient();
            await Expect(restored, RequestIds.ResumeSession);
            ticket.roomId = 27;
            Send(restored, ResponseIds.ResumeSession, ticket);
            await Expect(restored, RequestIds.SynchronizeState);
            Send(restored, ResponseIds.RoomState, state);
            Send(restored, ResponseIds.SynchronizeState, new SynchronizeStateResponse());
            await Until(() => !network.IsReconnecting);
            if (!network.IsConnected || !client.IsOwner || manager.ProcessId != pid) throw new Exception("복귀 시 봇 변경");
            Debug.Log("EXPOCHECK PASS same room restored with same PID");
            restored.Close();
            await Until(listener.Pending);
            using var lobby = listener.AcceptTcpClient();
            await Expect(lobby, RequestIds.ResumeSession);
            ticket.roomId = 0;
            Send(lobby, ResponseIds.ResumeSession, ticket);
            await Until(() => client.CurrentRoom == null && manager.ProcessId == null);
            if (!network.IsConnected) throw new Exception("로비 복귀 실패");
            Debug.Log("EXPOCHECK PASS bot stopped on lost membership");
            code = 0;
        }
        catch (Exception e) { Debug.LogException(e); }
        finally
        {
            listener.Stop();
            PlayerProfile.Nickname = before;
            EditorApplication.Exit(code);
        }
    }
}
#endif
