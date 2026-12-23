using UnityEngine;

public class HPScripts : MonoBehaviour
{
    public int Hp;
    public bool isPlayerSituation = true;  // 트루면 살아있 false 죽었
    public uint? ServerHp { get; private set; }

    internal void ApplyServerHp(uint? hp)
    {
        if (ServerHp == hp) return;
        ServerHp = hp;
        Hp = (int)(hp ?? 0);
        isPlayerSituation = hp != 0;
    }
    public void Damage(int damage)
    {
        Hp -= damage;
        //여기에 체력 표시 새로고침해서 보여주는 거 필요함
    }
}
