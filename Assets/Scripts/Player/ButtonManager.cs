using Eden.Network;
using Eden.Room;
using UnityEngine;
using UnityEngine.SceneManagement;

public class ButtonManager : MonoBehaviour
{
    public void ReturnToMain()
    {
        if (RoomClient.Instance?.CurrentRoom != null) return;

        // 메인에서 이름을 바꾸면 다음 접속 때 새 닉네임을 전송한다.
        GamePacketHandler.Instance?.Network.Disconnect();
        SceneManager.LoadScene("MainScene");
    }

    public void Login()
    {
        Debug.Log("로그인");
    }
    
    public void CreatRoom()
    {
        Debug.Log("CreatRoom");
    } 
    public void JoinRoom()
    {
        Debug.Log("JoinRoom");
    }
    public void SelectSeat()
    {
        Debug.Log("마우스 올리셨네여ㅇㅇ");
    }
    public void CustomButton()
    {
        Debug.Log("커스텀 ㄱㄱ?");
    }
    public void ChatButton()
    {
        Debug.Log("채팅좀 볼까여~");
    }
    public void SelectCard()
    {
        Debug.Log("요 카드 고르셨네여ㅇㅇ");
    }
    public void ShowJobInfo()
    {
        Debug.Log("직업 설명 보여줘");
    }
}
