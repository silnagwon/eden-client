using UnityEngine;

[CreateAssetMenu(fileName = "Job", menuName = "Scriptable Objects/Job")]
public class Job : ScriptableObject
{
    public enum PlayerID
    {
        Unknown = 0,
        Mafia = 1,
        Citizen = 2,
        Police = 3,
        Doctor = 4
    }
    /* --- 명세 ---
    1 이면 마피아
    2 시민
    3 경찰
    4 의사
       --- ---- --- */
}
