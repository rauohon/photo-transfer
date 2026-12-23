using System.Text.Json;

namespace PhotoTransfer;

/// <summary>폰마다 따로 기억하는 것: 글자 크기(E11), 즐겨찾기(T1), 마지막 폴더(T2).</summary>
public sealed class DeviceSettings
{
    public string Name { get; set; } = "";
    public int FontPct { get; set; } = 100;
    public string LastFolder { get; set; } = "";
    public List<string> Favorites { get; set; } = new();
}

public sealed class SettingsStore
{
    public Dictionary<string, DeviceSettings> Devices { get; set; } = new();
    public string LastDevice { get; set; } = "";
    /// <summary>자동 실행 물음에서 "다시 묻지 않음"을 체크했는지 (E15).</summary>
    public bool AutoRunDontAsk { get; set; }

    public DeviceSettings? Last() =>
        Devices.TryGetValue(LastDevice, out var d) ? d : Devices.Values.FirstOrDefault();

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    string path = "";

    public static SettingsStore Load(string? overridePath)
    {
        var p = overridePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PhotoTransfer", "settings.json");
        SettingsStore s;
        try { s = File.Exists(p) ? JsonSerializer.Deserialize<SettingsStore>(File.ReadAllText(p)) ?? new() : new(); }
        catch (Exception ex) { Log.Write("설정 읽기 실패, 새로 시작: " + ex.Message); s = new(); }
        s.path = p;
        return s;
    }

    /// <summary>처음 연결한 폰은 즐겨찾기 [사진] 하나로 시작한다 (T1).</summary>
    public DeviceSettings For(string deviceId, string name)
    {
        if (!Devices.TryGetValue(deviceId, out var d))
        {
            var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            d = new DeviceSettings { Name = name, LastFolder = pictures, Favorites = { pictures } };
            Devices[deviceId] = d;
            Save();
        }
        d.Name = name;
        if (LastDevice != deviceId) { LastDevice = deviceId; Save(); }
        return d;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) { Log.Write("설정 저장 실패: " + ex.Message); }
    }
}
