using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GaomonAnnotator;

internal static class GaomonWhitelist
{
    public static string ConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GaomonTablet",
        "DisableWinInk.cfg");

    public static string GaomonDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GaomonTablet");

    public static string CurrentAppName => Process.GetCurrentProcess().ProcessName;

    public static bool IsWhitelisted(out string statusMessage)
    {
        try
        {
            if (!File.Exists(ConfigPath))
            {
                statusMessage = "未找到 DisableWinInk.cfg";
                return false;
            }

            var root = JsonNode.Parse(File.ReadAllText(ConfigPath))?.AsObject();
            if (root == null)
            {
                statusMessage = "DisableWinInk.cfg 格式无效";
                return false;
            }

            int usingFlag = root["Using"]?.GetValue<int>() ?? 0;
            var apps = root["Apps"]?.AsArray();
            if (apps == null)
            {
                statusMessage = "DisableWinInk.cfg 缺少 Apps 列表";
                return false;
            }

            string target = CurrentAppName;
            bool found = apps.Any(n => string.Equals(n?.GetValue<string>(), target, StringComparison.OrdinalIgnoreCase));
            if (!found)
            {
                statusMessage = $"白名单缺少 \"{target}\"";
                return false;
            }

            if (usingFlag != 1)
            {
                statusMessage = "Using != 1，白名单未启用";
                return false;
            }

            statusMessage = $"已在白名单 ({target})";
            return true;
        }
        catch (Exception ex)
        {
            statusMessage = $"检查失败: {ex.Message}";
            return false;
        }
    }

    public static bool EnsureWhitelisted(out string message)
    {
        try
        {
            if (!File.Exists(ConfigPath))
            {
                message = $"配置文件不存在: {ConfigPath}";
                return false;
            }

            var root = JsonNode.Parse(File.ReadAllText(ConfigPath))?.AsObject();
            if (root == null)
            {
                message = "DisableWinInk.cfg 解析失败";
                return false;
            }

            var apps = root["Apps"]?.AsArray();
            if (apps == null)
            {
                apps = new JsonArray();
                root["Apps"] = apps;
            }

            string target = CurrentAppName;
            bool exists = apps.Any(n => string.Equals(n?.GetValue<string>(), target, StringComparison.OrdinalIgnoreCase));
            if (!exists)
            {
                apps.Add(target);
            }
            root["Using"] = 1;

            var opts = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(ConfigPath, root.ToJsonString(opts));
            message = exists
                ? $"\"{target}\" 已在白名单中"
                : $"已将 \"{target}\" 添加到 DisableWinInk.cfg";
            return true;
        }
        catch (Exception ex)
        {
            message = $"写入白名单失败: {ex.Message}";
            return false;
        }
    }

    public static bool RestartGaomonDriver(out string message)
    {
        try
        {
            string mainExe = Path.Combine(GaomonDir, "GaomonTablet.exe");
            if (!File.Exists(mainExe))
            {
                message = $"未找到驱动主程序: {mainExe}";
                return false;
            }

            string[] procNames = ["TabletDriver", "TabletServer", "GaomonTablet"];
            foreach (var name in procNames)
            {
                foreach (var proc in Process.GetProcessesByName(name))
                {
                    try
                    {
                        proc.Kill();
                        proc.WaitForExit(2000);
                    }
                    catch
                    {
                        // Ignore individual close failures
                    }
                    finally
                    {
                        proc.Dispose();
                    }
                }
            }

            Thread.Sleep(400);
            Process.Start(new ProcessStartInfo
            {
                FileName = mainExe,
                WorkingDirectory = GaomonDir,
                UseShellExecute = true
            });

            message = "已重启高漫驱动，原生 Wintab 压感配置已刷新";
            return true;
        }
        catch (Exception ex)
        {
            message = $"重启高漫驱动失败: {ex.Message}";
            return false;
        }
    }
}
