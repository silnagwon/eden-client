# Eden 클라이언트 TCP 통신

Unity 씬에서 활성 GameObject에 `Eden.Network.NetworkManager`를 붙이고 호출하는 쪽에서 참조를 연결한다. 기본 접속 주소는 `127.0.0.1:7777`이며 Inspector 또는 `ConnectAsync(host, port)`에서 변경할 수 있다. 자동 접속과 재접속은 하지 않는다.

## 닉네임 설정 예시

```csharp
using System;
using Eden.Network;
using Eden.Network.Protocol;
using UnityEngine;

public sealed class LobbyExample : MonoBehaviour
{
    [SerializeField] private NetworkManager network;

    private void OnEnable()
    {
        network.Register<SetNicknameResponse>(OnNickname);
        network.Register<RoomStateNotification>(OnRoomState);
    }

    private void OnDisable()
    {
        network.Unregister<SetNicknameResponse>(OnNickname);
        network.Unregister<RoomStateNotification>(OnRoomState);
    }

    public async void Join(string nickname)
    {
        try
        {
            if (!network.IsConnected)
                await network.ConnectAsync(destroyCancellationToken);
            await network.SendAsync(new SetNicknameRequest { nickname = nickname });
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { Debug.LogException(error); }
    }

    private void OnNickname(SetNicknameResponse response) =>
        Debug.Log($"닉네임 결과 {response.result}, 플레이어 {response.playerId}");

    private void OnRoomState(RoomStateNotification notification) =>
        Debug.Log($"방 {notification.roomId}");
}
```

- `SendAsync`는 요청을 즉시 MemoryPack으로 직렬화한다. 반환 작업은 해당 프레임을 스트림에 다 쓰면 완료된다. 게임 상태는 서버 응답과 알림에서 갱신한다.
- `Register<T>`와 `Unregister<T>`는 구체적인 수신 DTO 타입을 사용한다. 등록, 해제, 핸들러 실행은 Unity 메인 스레드에서 이뤄진다. 동일 타입에 여러 핸들러를 등록할 수 있으며 같은 핸들러는 한 번만 등록된다. 전달 중 구독 변경은 다음 패킷부터 적용되고 개별 핸들러 예외는 기록 후 다음 핸들러로 넘어간다.
- `Update()`는 수신 순서대로 프레임당 기본 64개까지 전달한다. 타입별 핸들러를 먼저 호출하고 기존 전체 수신 이벤트 `PacketReceived`에도 전달한다. 구독 중에 핸들러가 없는 타입은 건너뛴다.
- 직접 소비하려면 모든 구독을 해제하고 매 프레임 `network.TryDequeue(out var packet)`으로 읽는다. 구독자가 전혀 없으면 직접 폴링용으로 메시지가 쌓이므로 두 방식 중 하나를 사용한다.
- 연결 제한 시간은 10초다. 송수신 큐는 각각 256건이다. 송신 큐가 가득 차면 새 요청을 거절한다. 수신 큐가 가득 차면 연결을 종료한다.
- 원격 종료 시 자동 전달이 끝나면 `Disconnected`가 발생한다. 정상 종료이면 인자가 null이다. 폴링 방식에서는 종료 이벤트 후에도 다음 연결 성공 전까지 남은 패킷을 읽을 수 있다. `Disconnect()` 및 컴포넌트 비활성화는 접속을 취소하고 세션과 큐를 버린다.
- Inspector에서 **Enable Heartbeat**를 켜면 송신이 5초간 없을 때마다 `HeartbeatRequest`를 보낸다. 기본값은 꺼짐이다. 서버는 첫 하트비트부터 20초간 데이터가 없으면 연결을 닫으므로 직접 한 번만 보내지 않도록 주의한다.
- 헤더는 전체 크기(u16 LE), ID(u16 LE), 대상(u8) 순이다. 클라이언트는 송수신 모두 헤더 포함 8192바이트로 제한한다. DTO를 추가할 때는 백엔드와 동일한 필드 순서와 자료형으로 `Protocol`에 정의하고 `DtoIds.cs`와 `Core/PacketRegistry.cs`에 ID, 타입, 대상을 등록한다. 아래 호환성 검사에도 요청 예시를 추가한다.

## 로컬 검증

.NET 10 SDK와 같은 상위 폴더에 체크아웃한 `eden-backend`가 필요하다. 클라이언트 저장소 루트에서 실행한다.

```powershell
dotnet run --project Tests/Network/NetworkChecks.csproj
```

백엔드 위치가 다르면 `-p:BackendDir="D:/path/eden-backend/ConsoleApp1/eden-backend"`를 추가한다. 테스트는 서버 DTO와 패킷 코드를 읽어 클라이언트 테스트에 포함하며, 별도 서버 프로세스 없이 임시 루프백 포트로 통신한다.

### Unity Play Mode

Unity CLI와 프로젝트 버전의 Editor, NuGetForUnity로 복원한 MemoryPack이 필요하다. 저장소 루트에서 PowerShell로 실행한다. 스크립트는 `Temp/EdenNetworkPlayMode`에 네트워크 소스와 테스트용 설정을 복사한다. 원본 씬과 패키지 설정은 변경하지 않는다.

```powershell
# 로컬 루프백으로 메인 스레드, 종료, 재접속, 프레임 제한 검증
./Tests/Network/RunPlayMode.ps1

# 별도로 실행한 로컬 테스트 서버에서 닉네임과 방 생성, 응답 및 알림도 검증
./Tests/Network/RunPlayMode.ps1 -ServerPort 7777
```

서버 포트를 생략하면 실제 서버 테스트만 건너뛴다. 결과는 `Temp/EdenNetworkPlayMode/PlayMode.xml`에서 확인한다.
