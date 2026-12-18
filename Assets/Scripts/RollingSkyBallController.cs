using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class RollingSkyBallController : MonoBehaviour
{
    [Header("Speed Settings")]
    [Tooltip("自動向前衝刺速度")]
    public float forwardSpeed = 12.0f;
    [Tooltip("左右橫移速度")]
    public float horizontalSpeed = 9.0f;
    [Tooltip("標準跳躍向上推力")]
    public float jumpForce = 8.5f;

    [Header("Hardware / Tilt Settings")]
    public ArduinoReceiver arduino;
    [Tooltip("MPU-6050 加速度計靈敏度")]
    public float tiltSensitivity = 2.6f;
    [Tooltip("手部微抖死區")]
    public float tiltDeadzone = 0.04f;

    [Header("Balance Drift / Sway Settings (一般關卡與無盡模式自然左右偏移難度)")]
    public bool enableSway = false;
    public float swayIntensity = 0f;
    public float swayFrequency = 2.4f;
    private float currentSwayForce = 0f;
    public float CurrentSwayForce => currentSwayForce;

    [Header("Jump Pad Cooldown & Anti-Stack State")]
    private float lastJumpPadLaunchTime = -999f;
    public float LastJumpPadLaunchTime => lastJumpPadLaunchTime;
    private bool isJumpPadAirborne = false;
    public bool IsJumpPadAirborne => isJumpPadAirborne;

    [Header("Ground & Jump Polish")]
    public LayerMask groundLayer = ~0;
    public float groundCheckDistance = 0.65f;
    public float sphereCastRadius = 0.42f;
    public float coyoteTime = 0.15f;
    public float jumpBufferTime = 0.15f;

    private float coyoteTimer = 0f;
    private float jumpBufferTimer = 0f;

    private Rigidbody rb;
    private bool isGrounded = true;
    private bool isDead = false;
    private float currentHorizontalInput = 0f;
    private bool isEndlessMode = false;
    private bool isSkyTowerMode = false;
    private float baseForwardSpeed = 12.0f;
    private float currentForwardInput = 0f;
    /// <summary>天梯模式：控制器左右傾斜量 (-1~1，右為正)，由相機讀取來轉動視角。非天梯模式恆為 0。</summary>
    public float TiltSteer { get; private set; }
    private float lastUltrasonicDist = 50f;
    private float ultrasonicJumpCooldown = 0f;
    private bool ultrasonicArmed = false;      // 手需先「穩定」離開到門檻+5cm 外，才能再觸發一次跳躍
    private float ultrasonicFarTime = 0f;      // 連續處於門檻+5cm 外的時間
    private float ultrasonicNearTime = 0f;     // 連續處於門檻內的時間
    private const float UltrasonicConfirmTime = 0.08f; // 讀值需持續超過一筆 (Arduino 每 50ms 一筆)，單筆誤讀不算
    private float ultrasonicNoEchoTime = 0f;   // 連續收不到回波 (999) 的時間
    private const float UltrasonicNoEchoArmTime = 0.3f; // 約連續 3 筆 999 才當成「手已離開」

    // 加速度計：Arduino 送的是 m/s²，換算成 g
    private const float Gravity = 9.81f;
    private Vector2 tiltSmoothed = Vector2.zero;
    private Vector3 skyTowerSpawnPos = new Vector3(0, 1.5f, -4f);

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
        rb.constraints = RigidbodyConstraints.FreezeRotation; // 透過代碼平滑旋轉視覺，防止物理碰撞翻滾卡軌

        // 動態賦予零反彈無摩擦物理材質，徹底杜絕著陸碰撞反彈與跳躍殘留
        PhysicsMaterial zeroBounceMat = new PhysicsMaterial("BallZeroBounce");
        zeroBounceMat.bounciness = 0f;
        zeroBounceMat.bounceCombine = PhysicsMaterialCombine.Minimum;
        zeroBounceMat.dynamicFriction = 0.05f;
        zeroBounceMat.staticFriction = 0.05f;
        zeroBounceMat.frictionCombine = PhysicsMaterialCombine.Minimum;

        Collider col = GetComponent<Collider>();
        if (col != null) col.sharedMaterial = zeroBounceMat;
    }

    private KeyCode customKeyLeft = KeyCode.A;
    private KeyCode customKeyRight = KeyCode.D;
    private KeyCode customKeyJump = KeyCode.Space;

    void Start()
    {
        if (arduino == null) arduino = FindAnyObjectByType<ArduinoReceiver>();

        // 載入玩家自訂鍵盤按鍵與靈敏度
        ReloadSettings();

        isEndlessMode = (PlayerPrefs.GetInt("IsEndlessMode", 0) == 1);
        isSkyTowerMode = (PlayerPrefs.GetInt("IsSkyTowerMode", 0) == 1);
        baseForwardSpeed = forwardSpeed;

        if (isSkyTowerMode)
        {
            transform.position = skyTowerSpawnPos;
            if (rb != null) rb.linearVelocity = Vector3.zero;
        }

        // 裝備已購買解鎖之球體皮膚與拖尾光效
        ApplyEquippedSkin();
    }

    /// <summary>
    /// 即時重新載入最新鍵位與靈敏度 (供暫停設定面板修改後立即生效)
    /// </summary>
    public void ReloadSettings()
    {
        customKeyLeft = (KeyCode)PlayerPrefs.GetInt("Key_Left", (int)KeyCode.A);
        customKeyRight = (KeyCode)PlayerPrefs.GetInt("Key_Right", (int)KeyCode.D);
        customKeyJump = (KeyCode)PlayerPrefs.GetInt("Key_Jump", (int)KeyCode.Space);
        horizontalSpeed = PlayerPrefs.GetFloat("Keyboard_Speed", 9.0f);
        tiltSensitivity = PlayerPrefs.GetFloat("Tilt_Sensitivity", 2.6f);
        tiltDeadzone = PlayerPrefs.GetFloat("Tilt_Deadzone", 0.04f);
        // 自動左右飄移 (Sway) 已停用：一律關閉且強度為 0 (欄位保留以維持場景序列化)
        enableSway = false;
        swayIntensity = 0f;
    }

    /// <summary>
    /// 即時套用玩家在商店中選擇的球體皮膚材質與霓虹光效
    /// </summary>
    public void ApplyEquippedSkin()
    {
        int skinIndex = PlayerPrefs.GetInt("EquippedBallSkin", 0);
        MeshRenderer mr = GetComponent<MeshRenderer>();
        if (mr == null) return;

        Material mat = new Material(Shader.Find("Standard"));
        Color themeColor = new Color(0f, 0.75f, 1f);

        switch (skinIndex)
        {
            case 0: // 經典電藍 (Classic Blue)
                themeColor = new Color(0f, 0.75f, 1f);
                mat.color = themeColor;
                mat.SetColor("_EmissionColor", new Color(0f, 0.35f, 0.8f));
                mat.SetFloat("_Metallic", 0.3f);
                mat.SetFloat("_Glossiness", 0.9f);
                break;
            case 1: // 霓虹烈焰 (Neon Flame)
                themeColor = new Color(1f, 0.22f, 0.05f);
                mat.color = themeColor;
                mat.SetColor("_EmissionColor", new Color(1.2f, 0.25f, 0f));
                mat.SetFloat("_Metallic", 0.5f);
                mat.SetFloat("_Glossiness", 0.95f);
                break;
            case 2: // 賽博矩陣 (Cyber Matrix)
                themeColor = new Color(0.05f, 1f, 0.3f);
                mat.color = themeColor;
                mat.SetColor("_EmissionColor", new Color(0.1f, 1.2f, 0.35f));
                mat.SetFloat("_Metallic", 0.6f);
                mat.SetFloat("_Glossiness", 0.85f);
                break;
            case 3: // 黃金至尊 (Golden Spark)
                themeColor = new Color(1f, 0.85f, 0.15f);
                mat.color = themeColor;
                mat.SetColor("_EmissionColor", new Color(1.4f, 1.0f, 0.2f));
                mat.SetFloat("_Metallic", 0.95f);
                mat.SetFloat("_Glossiness", 0.98f);
                break;
            case 4: // 銀河虛空 (Void Galaxy)
                themeColor = new Color(0.65f, 0.1f, 1f);
                mat.color = themeColor;
                mat.SetColor("_EmissionColor", new Color(0.85f, 0.15f, 1.4f));
                mat.SetFloat("_Metallic", 0.85f);
                mat.SetFloat("_Glossiness", 0.95f);
                break;
        }

        mat.EnableKeyword("_EMISSION");
        mr.material = mat;

        // 綁定動態霓虹軌跡拖尾 (TrailRenderer)
        TrailRenderer tr = GetComponent<TrailRenderer>();
        if (tr == null) tr = gameObject.AddComponent<TrailRenderer>();
        // 拖尾視覺特效改由 BallTrail3D 管理 (使用此 TrailRenderer 當核心光帶 + 光暈帶 + 火花粒子)
        BallTrail3D fx = GetComponent<BallTrail3D>();
        if (fx == null) fx = gameObject.AddComponent<BallTrail3D>();
        fx.ApplySkin(themeColor);
    }

    void Update()
    {
        if (isDead) return;

        CheckGrounded();
        ReadInputs();

        // 倒數土狼時間與跳躍緩衝
        if (coyoteTimer > 0f) coyoteTimer -= Time.deltaTime;
        if (jumpBufferTimer > 0f) jumpBufferTimer -= Time.deltaTime;

        // 若玩家按下 Space 或自訂跳躍鍵，記錄進跳躍緩衝 (150ms 窗口)
        if (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(customKeyJump))
        {
            jumpBufferTimer = jumpBufferTime;
        }

        // 超音波手勢跳躍：手持實體裝置朝電腦螢幕往前推進跳躍
        if (arduino != null)
        {
            if (ultrasonicJumpCooldown > 0f) ultrasonicJumpCooldown -= Time.deltaTime;

            float dist = arduino.distance;
            float jumpThresh = PlayerPrefs.GetFloat("Jump_Distance", 20.0f);

            // 跳躍條件：手先穩定離開到「門檻+5cm」外 (上膛)，再穩定推進到門檻內 → 跳一次。
            // Arduino 沒收到回波時送 999：手移開後感測器前方常是空曠處，會一直是 999。
            // 舊版把 999 一律當無效讀數 → 永遠無法上膛 → 推手不會跳 (預演時「距離跑到 999 判定失靈」)。
            // 現在 999 持續 0.3 秒以上就視為「手已離開」可上膛；單筆掉失 (約 0.1 秒) 仍不算，
            // 避免前方近距離物體回波偶爾掉一筆就被當成推手。≤2cm 仍是無效讀數。
            bool noEcho = dist >= 300f;
            bool valid = dist > 2f && !noEcho;
            bool far = valid && dist > jumpThresh + 5f;
            bool near = valid && dist <= jumpThresh;

            ultrasonicFarTime = far ? ultrasonicFarTime + Time.deltaTime : 0f;
            ultrasonicNearTime = near ? ultrasonicNearTime + Time.deltaTime : 0f;
            ultrasonicNoEchoTime = noEcho ? ultrasonicNoEchoTime + Time.deltaTime : 0f;

            if (ultrasonicFarTime >= UltrasonicConfirmTime || ultrasonicNoEchoTime >= UltrasonicNoEchoArmTime)
                ultrasonicArmed = true;

            if (ultrasonicArmed && ultrasonicNearTime >= UltrasonicConfirmTime && ultrasonicJumpCooldown <= 0f)
            {
                jumpBufferTimer = jumpBufferTime;
                ultrasonicJumpCooldown = 0.35f;
                ultrasonicArmed = false;
            }
            if (valid) lastUltrasonicDist = dist;
        }

        // 當處於跳躍緩衝期且具備起跳條件時，立即起跳！
        if (jumpBufferTimer > 0f && CanJump())
        {
            Jump();
        }

        // 無盡模式下隨著前進里程逐步提升速度
        if (isEndlessMode)
        {
            forwardSpeed = baseForwardSpeed + Mathf.Min(10.0f, (transform.position.z / 100f) * 1.2f);
        }

        // 掉落深淵判定 (天梯模式採硬派墜落重爬，常規模式死亡)
        if (isSkyTowerMode)
        {
            if (transform.position.y < -15.0f)
            {
                // 硬派 Only Up：跌入最底層虛空，傳送回 0 米起點重新攀登！
                transform.position = skyTowerSpawnPos;
                if (rb != null) rb.linearVelocity = Vector3.zero;
                AudioManager.Instance?.PlayFall();
            }
        }
        else
        {
            if (transform.position.y < -5.0f)
            {
                Die("墜落虛空深淵！");
            }
        }
    }

    void FixedUpdate()
    {
        if (isDead) return;
        // 剛體被設為 Kinematic 時 (教學完成畫面、通關/死亡凍結) 不可設定速度，否則每幀噴出警告
        if (rb == null || rb.isKinematic) return;

        if (isSkyTowerMode)
        {
            // 通天天梯：依相機視角水平朝向前後左右移動 (玩家視角轉向哪裡，前推就往哪裡跑)
            Vector3 camForward = Vector3.forward;
            Vector3 camRight = Vector3.right;
            if (Camera.main != null)
            {
                camForward = Camera.main.transform.forward;
                camForward.y = 0f;
                if (camForward.sqrMagnitude > 0.001f) camForward.Normalize();

                camRight = Camera.main.transform.right;
                camRight.y = 0f;
                if (camRight.sqrMagnitude > 0.001f) camRight.Normalize();
            }

            Vector3 moveDir = (camForward * currentForwardInput + camRight * currentHorizontalInput);

            // 【通天天梯平穩靜止判定】：
            // 當玩家保持手持設備平穩（輸入量微弱 < 0.05）時，啟動主動強力阻尼煞車，球體迅速完全定格靜止，絕不飄移滑步！
            if (moveDir.sqrMagnitude < 0.003f)
            {
                Vector3 vel = rb.linearVelocity;
                vel.x = Mathf.MoveTowards(vel.x, 0f, 60f * Time.fixedDeltaTime);
                vel.z = Mathf.MoveTowards(vel.z, 0f, 60f * Time.fixedDeltaTime);
                if (vel.x * vel.x + vel.z * vel.z < 0.04f)
                {
                    vel.x = 0f;
                    vel.z = 0f;
                }
                rb.linearVelocity = vel;
            }
            else
            {
                if (moveDir.sqrMagnitude > 1f) moveDir.Normalize();
                Vector3 targetVel = moveDir * horizontalSpeed;

                Vector3 vel = rb.linearVelocity;
                vel.x = Mathf.MoveTowards(vel.x, targetVel.x, 35f * Time.fixedDeltaTime);
                vel.z = Mathf.MoveTowards(vel.z, targetVel.z, 35f * Time.fixedDeltaTime);
                rb.linearVelocity = vel;
            }
        }
        else
        {
            // 常規跑酷與無盡模式：計算水平速度與固定向前速度
            float targetVx = currentHorizontalInput * horizontalSpeed;

            // 自動左右飄移 (Sway) 已移除：側向速度僅來自玩家輸入。
            currentSwayForce = 0f;

            Vector3 vel = rb.linearVelocity;
            vel.x = targetVx;
            vel.z = forwardSpeed;
            rb.linearVelocity = vel;
        }
    }

    void ReadInputs()
    {
        float keyboardInput = 0f;
        if (Input.GetKey(customKeyLeft) || Input.GetKey(KeyCode.LeftArrow)) keyboardInput -= 1f;
        if (Input.GetKey(customKeyRight) || Input.GetKey(KeyCode.RightArrow)) keyboardInput += 1f;

        float forwardKb = 0f;
        if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) forwardKb += 1f;
        if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) forwardKb -= 1f;

        float tiltInput = 0f;
        float pitchInput = 0f;
        if (arduino != null)
        {
            // 死區至少 0.08g (約 4.5 度)：感測器平放時本身就有約 ±0.05g 的偏差與抖動
            float activeDeadzone = Mathf.Max(tiltDeadzone, isSkyTowerMode ? 0.09f : 0.08f);

            // 加速度 m/s² → g (平放 = 0，與畫面上顯示的三軸數值一致)，再平滑去抖
            Vector2 accelG = new Vector2(arduino.acceleration.x, arduino.acceleration.y) / Gravity;
            tiltSmoothed = Vector2.Lerp(tiltSmoothed, accelG, Time.deltaTime * 12f);

            // X 軸代表左右傾角 (正規化後套非線性曲線)
            float rawTilt = tiltSmoothed.x;
            if (Mathf.Abs(rawTilt) > activeDeadzone)
            {
                float sign = Mathf.Sign(rawTilt);
                float normTilt = Mathf.Clamp01((Mathf.Abs(rawTilt) - activeDeadzone) / (1.0f - activeDeadzone));
                tiltInput = sign * Mathf.Pow(normTilt, 1.15f) * tiltSensitivity;
                tiltInput = Mathf.Clamp(tiltInput, -1f, 1f);
            }

            // Y 軸代表前後傾角 (前傾往前跑，後傾往後跑)
            float rawPitch = tiltSmoothed.y;
            if (Mathf.Abs(rawPitch) > activeDeadzone)
            {
                float sign = Mathf.Sign(rawPitch);
                float normPitch = Mathf.Clamp01((Mathf.Abs(rawPitch) - activeDeadzone) / (1.0f - activeDeadzone));
                pitchInput = sign * Mathf.Pow(normPitch, 1.15f) * tiltSensitivity;
                pitchInput = Mathf.Clamp(pitchInput, -1f, 1f);
            }
        }

        // 雙軌融合：鍵盤或硬體體感
        if (isSkyTowerMode)
        {
            // 天梯模式：控制器沒有搖桿，左右傾斜改為轉動視角 (相機讀 TiltSteer)；左右平移只留給鍵盤
            TiltSteer = tiltInput;
            currentHorizontalInput = keyboardInput;
            // 預演回饋：天梯模式控制器「往下傾 = 前進、往上傾 = 後退」較直覺，前後方向反過來 (鍵盤 W/S 不受影響)
            pitchInput = -pitchInput;
        }
        else
        {
            TiltSteer = 0f;
            currentHorizontalInput = (Mathf.Abs(keyboardInput) > 0.01f) ? keyboardInput : tiltInput;
        }
        currentForwardInput = (Mathf.Abs(forwardKb) > 0.01f) ? forwardKb : pitchInput;
    }

    void CheckGrounded()
    {
        Vector3 origin = transform.position;
        RaycastHit hit;

        // 1. 球體向下投射 (SphereCast) 檢測：半徑 0.42m，向下偵測 0.25m
        // 徹底免疫 8cm 地磚拼縫漏檢
        bool grounded = Physics.SphereCast(origin, sphereCastRadius, Vector3.down, out hit, 0.25f, groundLayer, QueryTriggerInteraction.Ignore);

        // 2. 備援向下三點射線檢測 (中心、左偏、右偏)
        if (!grounded)
        {
            grounded = Physics.Raycast(origin, Vector3.down, groundCheckDistance, groundLayer, QueryTriggerInteraction.Ignore) ||
                       Physics.Raycast(origin + Vector3.left * 0.35f, Vector3.down, groundCheckDistance, groundLayer, QueryTriggerInteraction.Ignore) ||
                       Physics.Raycast(origin + Vector3.right * 0.35f, Vector3.down, groundCheckDistance, groundLayer, QueryTriggerInteraction.Ignore);
        }

        isGrounded = grounded;
        if (isGrounded)
        {
            coyoteTimer = coyoteTime;
            isJumpPadAirborne = false; // 重新著陸，解除跳台空中狀態
        }
    }

    private void OnCollisionStay(Collision collision)
    {
        // 碰撞接面法線向上檢測 (物理層面雙重保證)
        for (int i = 0; i < collision.contactCount; i++)
        {
            if (collision.GetContact(i).normal.y > 0.4f)
            {
                isGrounded = true;
                coyoteTimer = coyoteTime;
                isJumpPadAirborne = false; // 著陸解除跳台空中保護
                break;
            }
        }
    }

    public void Jump()
    {
        if (isDead) return;
        if (!CanJump()) return;

        coyoteTimer = 0f;
        jumpBufferTimer = 0f;
        isGrounded = false;

        Vector3 vel = rb.linearVelocity;
        vel.y = jumpForce;
        rb.linearVelocity = vel;

        AudioManager.Instance?.PlayJump();
    }

    public void Launch(float launchForce, float forwardBoost)
    {
        if (isDead) return;
        if (isJumpPadAirborne) return; // 處於跳台空中尚未著陸前，嚴禁再次被任何相鄰跳台二段觸發！
        if (Time.time - lastJumpPadLaunchTime < 0.6f) return; // 全域彈跳冷卻防止三連彈跳墊連續引爆
        lastJumpPadLaunchTime = Time.time;
        isJumpPadAirborne = true;

        Vector3 vel = rb.linearVelocity;
        // 限制跳躍力量上限為 13.5f，杜絕異常疊加飛天
        vel.y = Mathf.Clamp(launchForce, 8.0f, 13.5f);
        if (!isSkyTowerMode)
        {
            vel.z = forwardSpeed * Mathf.Min(forwardBoost, 1.4f);
        }
        else
        {
            if (Mathf.Abs(currentForwardInput) > 0.1f) vel.z = currentForwardInput * forwardSpeed * 1.2f;
        }
        rb.linearVelocity = vel;
        isGrounded = false;
        coyoteTimer = 0f;
        jumpBufferTimer = 0f;
        AudioManager.Instance?.PlayJump();
    }

    public void Die(string reason)
    {
        if (isDead) return;
        isDead = true;

        // 凍結物理並觸發結算
        rb.linearVelocity = Vector3.zero;
        rb.isKinematic = true;

        AudioManager.Instance?.PlayFall();

        RollingSkyGameManager gm = FindAnyObjectByType<RollingSkyGameManager>();
        if (gm != null)
        {
            gm.TriggerGameOver(reason);
        }
    }

    public bool CanJump() => !isDead && (isGrounded || coyoteTimer > 0f);
    public bool IsGrounded => isGrounded || coyoteTimer > 0f;
    public bool IsDead => isDead;
}
