using UnityEngine;

public class RollingSkyJumpDetector : MonoBehaviour
{
    [Header("References")]
    public ArduinoReceiver arduino;
    public RollingSkyBallController ball;

    [Header("Ultrasonic Gesture Settings")]
    [Tooltip("手掌壓入此距離內視為跳躍觸發 (cm)")]
    public float triggerDistance = 20.0f;
    [Tooltip("最大感應邊界，超過視為無手掌 (cm)")]
    public float maxDetectionDistance = 45.0f;
    [Tooltip("跳躍冷卻時間，防止單次手勢重複連跳 (秒)")]
    public float jumpCooldown = 0.35f;

    private float cooldownTimer = 0f;

    private KeyCode customKeyJump = KeyCode.Space;

    void Start()
    {
        if (arduino == null) arduino = FindAnyObjectByType<ArduinoReceiver>();
        if (ball == null) ball = GetComponent<RollingSkyBallController>();

        // 載入自訂跳躍鍵與超音波跳躍距離
        customKeyJump = (KeyCode)PlayerPrefs.GetInt("Key_Jump", (int)KeyCode.Space);
        triggerDistance = PlayerPrefs.GetFloat("Jump_Distance", 20.0f); // 與設定選單/球體控制器共用同一個 key
    }

    void Update()
    {
        if (cooldownTimer > 0)
        {
            cooldownTimer -= Time.deltaTime;
        }

        // 1. 鍵盤測試跳躍 (自訂鍵 / Space)
        if (Input.GetKeyDown(customKeyJump) || Input.GetKeyDown(KeyCode.Space))
        {
            TriggerJump($"鍵盤 [{customKeyJump}]");
            return;
        }

        // 超音波跳躍統一由 RollingSkyBallController 判定 (上膛→觸發、忽略 999 無效讀數)。
        // 這裡不再重複偵測：舊邏輯會在開局或回波掉失 (999) 後，因前方近距離物體而誤跳。
    }

    void TriggerJump(string source)
    {
        if (ball != null && ball.CanJump())
        {
            cooldownTimer = jumpCooldown;
            ball.Jump();
            Debug.Log($"[JumpDetector] 跳躍觸發！來源: {source}");
        }
    }
}
