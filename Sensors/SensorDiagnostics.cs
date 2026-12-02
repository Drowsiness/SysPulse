using System.Management;
using System.Text;
using LibreHardwareMonitor.Hardware;

namespace SysPulse.Sensors;

/// <summary>把本机能读到的所有传感器写进文本，便于排查“某个温度读不到”的原因。</summary>
internal static class SensorDiagnostics
{
    public static string Dump()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== SysPulse 传感器探测 " + DateTime.Now + " ===");
        sb.AppendLine("Elevated: " + SensorHub.IsElevated);
        sb.AppendLine();

        // ---- LibreHardwareMonitor ----
        sb.AppendLine("=== LibreHardwareMonitor ===");
        Computer? computer = null;
        try
        {
            computer = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsMotherboardEnabled = true,
                IsStorageEnabled = true,
                IsMemoryEnabled = true,
                IsControllerEnabled = true,
                IsPsuEnabled = true,
                IsBatteryEnabled = true
            };
            computer.Open();
            foreach (IHardware hw in computer.Hardware)
                DumpHardware(hw, sb, 0);
        }
        catch (Exception ex)
        {
            sb.AppendLine("LHM 失败: " + ex);
        }
        finally
        {
            try { computer?.Close(); } catch { }
        }

        sb.AppendLine();
        sb.AppendLine("=== WMI 温度源 ===");
        DumpWmi(sb, @"root\wmi", "SELECT * FROM MSAcpi_ThermalZoneTemperature", "MSAcpi_ThermalZoneTemperature");
        DumpWmi(sb, @"root\wmi", "SELECT * FROM MSAcpi_ThermalZoneTemperature", "MSAcpi_ThermalZoneTemperature");

        sb.AppendLine();
        sb.AppendLine("=== Lenovo WMI ===");
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM LENOVO_GAMEZONE_DATA");
            foreach (ManagementObject obj in searcher.Get())
            {
                sb.AppendLine("实例: " + obj.Path);
                foreach (PropertyData p in obj.Properties)
                    sb.AppendLine("  属性: " + p.Name + " = " + (p.Value is Array a ? $"byte[{a.Length}]" : p.Value));

                // 尝试调用各种可能的取值方法
                foreach (string methodName in new[] { "GetGameZoneData", "GetData", "GetSensorData", "GetGameZoneValue", "GetValue" })
                {
                    foreach (byte[] arg in new[]
                             {
                                 Array.Empty<byte>(),
                                 new byte[] { 0x00, 0x00, 0x00, 0x00 },
                                 new byte[] { 0x01, 0x00, 0x00, 0x00 },
                                 new byte[] { 0x02, 0x00, 0x00, 0x00 }
                             })
                    {
                        try
                        {
                            var inParams = obj.GetMethodParameters(methodName);
                            if (inParams.Properties.Count > 0)
                            {
                                var first = inParams.Properties.Cast<PropertyData>().First();
                                first.Value = arg;
                            }

                            var outParams = obj.InvokeMethod(methodName, inParams, null);
                            if (outParams == null)
                                continue;

                            var text = new StringBuilder();
                            foreach (PropertyData p in outParams.Properties)
                                text.Append($"{p.Name}={FormatValue(p.Value)} ");
                            sb.AppendLine($"  调用 {methodName}(arg={arg.Length}) => {text}");
                        }
                        catch (Exception ex)
                        {
                            sb.AppendLine($"  调用 {methodName}(arg={arg.Length}) 失败: {ex.Message}");
                            break;
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("Lenovo 失败: " + ex.Message);
        }

        sb.AppendLine();
        sb.AppendLine("=== root\\wmi 相关类 ===");
        try
        {
            using var searcher = new ManagementObjectSearcher(new ObjectQuery("SELECT * FROM meta_class"));
            searcher.Scope = new ManagementScope(@"root\wmi");
            using var classSearcher = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM meta_class");
            foreach (ManagementObject cls in classSearcher.Get())
            {
                string name = cls["__CLASS"]?.ToString() ?? "";
                if (name.Contains("LENOVO", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("GAMEZONE", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("INTEL", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("DPTF", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("THERMAL", StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append($"  {name}:");
                    try
                    {
                        foreach (MethodData md in ((ManagementClass)cls).Methods)
                            sb.Append($" {md.Name}({string.Join(",", md.InParameters?.Properties.Cast<PropertyData>().Select(p => p.Name) ?? Enumerable.Empty<string>())})");
                    }
                    catch
                    {
                        // ignore
                    }
                    sb.AppendLine();
                }
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("类枚举失败: " + ex.Message);
        }

        sb.AppendLine();
        sb.AppendLine("=== LENOVO_SR_DATA 传感器读取 ===");
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM LENOVO_SR_DATA");
            foreach (ManagementObject obj in searcher.Get())
            {
                for (int type = 0; type <= 24; type++)
                {
                    string? result = TrySensorCall(obj, "GetDataValue", type);
                    if (result != null)
                        sb.AppendLine($"  GetDataValue({type}) = {result}");
                }

                for (int type = 0; type <= 8; type++)
                {
                    string? cap = TrySensorCall(obj, "GetCapability", type);
                    if (cap != null)
                        sb.AppendLine($"  GetCapability({type}) = {cap}");
                }
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("LENOVO_SR_DATA 失败: " + ex.Message);
        }

        sb.AppendLine();
        sb.AppendLine("=== MSR 直读 (WinRing0 设备) ===");
        try
        {
            using var msr = new CpuTemperatureMsr();
            sb.AppendLine("设备可用: " + msr.Available);
            sb.AppendLine("CPU 温度: " + (msr.Read()?.ToString("0.0") ?? "null"));
        }
        catch (Exception ex)
        {
            sb.AppendLine("MSR 失败: " + ex.Message);
        }

        sb.AppendLine();
        sb.AppendLine("=== 电池温度 ===");
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM BatteryTemperature");
            foreach (ManagementObject obj in searcher.Get())
                sb.AppendLine("电池温度: " + obj["Temperature"]);
        }
        catch (Exception ex)
        {
            sb.AppendLine("电池温度失败: " + ex.Message);
        }

        return sb.ToString();
    }

    private static string? TrySensorCall(ManagementObject obj, string method, int type)
    {
        foreach (object value in new object[] { (uint)type, type, type.ToString() })
        {
            try
            {
                var inParams = obj.GetMethodParameters(method);
                if (inParams.Properties.Count == 0)
                    return null;
                inParams.Properties.Cast<PropertyData>().First().Value = value;
                var outParams = obj.InvokeMethod(method, inParams, null);
                if (outParams == null)
                    return null;

                var parts = new List<string>();
                foreach (PropertyData p in outParams.Properties)
                    parts.Add($"{p.Name}={FormatValue(p.Value)}");
                return string.Join(" ", parts);
            }
            catch
            {
                // 试下一种参数类型
            }
        }
        return null;
    }

    private static string FormatValue(object? value)
    {
        return value switch
        {
            null => "null",
            byte[] bytes => "[" + string.Join(",", bytes.Select(b => b.ToString("X2"))) + "]",
            _ => value.ToString() ?? ""
        };
    }

    private static void DumpHardware(IHardware hardware, StringBuilder sb, int depth)
    {
        string indent = new(' ', depth * 2);
        try
        {
            hardware.Update();
        }
        catch (Exception ex)
        {
            sb.AppendLine($"{indent}[{hardware.HardwareType}] {hardware.Name} 更新失败: {ex.Message}");
            return;
        }

        sb.AppendLine($"{indent}[{hardware.HardwareType}] {hardware.Name}");
        foreach (ISensor sensor in hardware.Sensors)
        {
            if (sensor.SensorType is SensorType.Temperature or SensorType.Load or SensorType.Power or SensorType.Frequency)
                sb.AppendLine($"{indent}   {sensor.SensorType,-12} {sensor.Name,-28} = {sensor.Value?.ToString("0.0") ?? "null"}");
        }

        foreach (IHardware sub in hardware.SubHardware)
            DumpHardware(sub, sb, depth + 1);
    }

    private static void DumpWmi(StringBuilder sb, string scope, string query, string label)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(scope, query);
            int count = 0;
            foreach (ManagementObject obj in searcher.Get())
            {
                count++;
                var temp = obj["CurrentTemperature"];
                if (temp != null)
                {
                    double kelvin = Convert.ToDouble(temp) / 10.0;
                    sb.AppendLine($"{label}: {obj["InstanceName"]} = {kelvin - 273.15:0.0} °C");
                }
            }
            if (count == 0)
                sb.AppendLine(label + ": 没有实例");
        }
        catch (Exception ex)
        {
            sb.AppendLine($"{label} 失败: {ex.Message}");
        }
    }
}

