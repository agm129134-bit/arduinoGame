using System;
using System.IO.Ports;
using System.Threading;
using UnityEngine;

public class ArduinoReceiver : MonoBehaviour
{
    [Header("Serial Port Settings")]
    public string portName = "COM3";
    public int baudRate = 9600;

    private SerialPort serialPort;
    private Thread readThread;
    private bool isRunning = false;

    [Header("Arduino Live Data")]
    public float distance = 50f;
    public Vector3 acceleration = Vector3.zero;
    public Vector2 joystick = new Vector2(500, 500);
    public bool isButtonPressed = false;

    public bool IsConnected => serialPort != null && serialPort.IsOpen;

    // 搖桿沒接時 A0/A1 空接，讀值每筆在數百單位間來回跳 (例: 712 → 864 → 695 → 882)。
    // 真人手推不可能每 50ms 反轉方向一次，偵測到這種抖動就把搖桿視為未連接，固定回報中心值。
    public bool JoystickFloating { get; private set; } = true; // 開機先視為未連接，穩定約 2 秒才啟用，避免開頭幾筆雜訊移動選單
    private Vector2 lastRawJoy = new Vector2(512, 512);
    private Vector2 lastJoyDelta = Vector2.zero;
    private int joyNoiseScore = 40;
    private const float JoyFlipThreshold = 60f;
    private const int JoyNoiseOn = 4;     // 連續約 4 次反轉 → 判定空接
    private const int JoyNoiseMax = 40;   // 約 2 秒沒有反轉才解除

    void FilterJoystick(Vector2 raw)
    {
        Vector2 delta = raw - lastRawJoy;
        bool flipX = Mathf.Abs(delta.x) > JoyFlipThreshold && Mathf.Abs(lastJoyDelta.x) > JoyFlipThreshold && Mathf.Sign(delta.x) != Mathf.Sign(lastJoyDelta.x);
        bool flipY = Mathf.Abs(delta.y) > JoyFlipThreshold && Mathf.Abs(lastJoyDelta.y) > JoyFlipThreshold && Mathf.Sign(delta.y) != Mathf.Sign(lastJoyDelta.y);

        if (flipX || flipY) joyNoiseScore = Mathf.Min(joyNoiseScore + 10, JoyNoiseMax);
        else if (joyNoiseScore > 0) joyNoiseScore--;

        if (joyNoiseScore >= JoyNoiseOn * 10) JoystickFloating = true;
        else if (joyNoiseScore == 0) JoystickFloating = false;

        lastJoyDelta = delta;
        lastRawJoy = raw;
        joystick = JoystickFloating ? new Vector2(512, 512) : raw;
    }

    void Awake()
    {
        // 確保切換場景或重複加載時不會中斷
        distance = 50f;
        // 套用設定選單儲存的 COM Port (控制器分頁)
        portName = PlayerPrefs.GetString("COM_Port", portName);
        OpenConnection();
    }

    /// <summary>
    /// 以新的 COM Port 重新連線 (設定選單修改 COM Port 後呼叫)
    /// </summary>
    public void Reconnect(string newPort)
    {
        if (string.IsNullOrWhiteSpace(newPort)) return;
        CloseConnection();
        portName = newPort.Trim().ToUpperInvariant();
        distance = 50f;
        OpenConnection();
    }

    void CloseConnection()
    {
        isRunning = false;
        if (readThread != null && readThread.IsAlive)
            readThread.Join(200);
        readThread = null;

        if (serialPort != null)
        {
            try { if (serialPort.IsOpen) serialPort.Close(); } catch (Exception) { }
            serialPort = null;
        }
    }

    void OpenConnection()
    {
        try
        {
            serialPort = new SerialPort(portName, baudRate);
            serialPort.ReadTimeout = 50;
            serialPort.Open();
            isRunning = true;
            readThread = new Thread(ReadSerialData);
            readThread.IsBackground = true;
            readThread.Start();
            Debug.Log($"[ArduinoReceiver] 連線成功！(Port: {portName})");
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[ArduinoReceiver] 未檢測到實體 Arduino 硬體 ({portName})，已自動切換至純鍵盤測試模式: {e.Message}");
        }
    }

    void ReadSerialData()
    {
        SerialPort sp = serialPort; // 區域參考，避免 Reconnect 時欄位被換掉造成 NullReference
        while (isRunning && sp != null && sp.IsOpen)
        {
            try
            {
                string data = sp.ReadLine();
                ParseData(data);
            }
            catch (TimeoutException) { }
            catch (Exception) { }
        }
    }

    void ParseData(string data)
    {
        if (string.IsNullOrEmpty(data)) return;
        string[] parts = data.Split('|');
        Vector2 rawJoy = lastRawJoy;
        bool gotJoy = false;
        foreach (string part in parts)
        {
            string[] kvp = part.Split(':');
            if (kvp.Length == 2)
            {
                string key = kvp[0].Trim();
                if (float.TryParse(kvp[1].Trim(), out float value))
                {
                    switch (key)
                    {
                        case "D": distance = value; break;
                        case "AX": acceleration.x = value; break;
                        case "AY": acceleration.y = value; break;
                        case "AZ": acceleration.z = value; break;
                        case "JX": rawJoy.x = value; gotJoy = true; break;
                        case "JY": rawJoy.y = value; gotJoy = true; break;
                        case "B": isButtonPressed = (value == 1); break;
                    }
                }
            }
        }
        if (gotJoy) FilterJoystick(rawJoy);
    }

    void OnApplicationQuit()
    {
        CloseConnection();
    }

    void OnDestroy()
    {
        CloseConnection();
    }
}
