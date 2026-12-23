using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>The System tab: the card's short name, the processor's temperature and fan from a hardware monitor's sensors.</summary>
public class SensorsTests
{
    [Theory]
    [InlineData("NVIDIA GeForce RTX 4060 Laptop GPU", "RTX 4060")]
    [InlineData("NVIDIA GeForce GTX 1650", "GTX 1650")]
    [InlineData("NVIDIA RTX A2000", "RTX A2000")]
    [InlineData("AMD Radeon RX 5700 XT", "RX 5700 XT")]
    [InlineData("AMD Radeon(TM) RX 7800 XT", "RX 7800 XT")]
    [InlineData("AMD Radeon 780M Graphics", "Radeon 780M")]
    [InlineData("AMD Radeon(TM) Graphics", "Radeon")]
    [InlineData("Intel(R) UHD Graphics 770", "UHD 770")]
    [InlineData("Intel(R) Iris(R) Xe Graphics", "Iris Xe")]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", "Arc A770")]
    [InlineData("Microsoft Basic Display Adapter", "Microsoft Basic Display")]
    public void A_card_is_named_by_what_tells_it(string full, string shortName) => Assert.Equal(shortName, SystemStats.ShortGpuName(full));

    private static HardwareSensors.Sensor S(string name, string type, string parent, float value) => new(name, type, parent, value);

    [Fact]
    public void The_processor_temperature_is_its_package_or_tctl()
    {
        Assert.Equal(61, HardwareSensors.CpuTemperature([S("Core #1", "Temperature", "/intelcpu/0", 58), S("CPU Package", "Temperature", "/intelcpu/0", 61), S("GPU Core", "Temperature", "/gpu-nvidia/0", 70)]));
        Assert.Equal(54, HardwareSensors.CpuTemperature([S("Core (Tctl/Tdie)", "Temperature", "/amdcpu/0", 54), S("CCD1 (Tdie)", "Temperature", "/amdcpu/0", 52)]));
        Assert.Equal(66, HardwareSensors.CpuTemperature([S("Core #1", "Temperature", "/intelcpu/0", 60), S("Core #2", "Temperature", "/intelcpu/0", 66)]));
        Assert.Null(HardwareSensors.CpuTemperature([S("GPU Core", "Temperature", "/gpu-amd/0", 40)]));
    }

    [Fact]
    public void The_processor_fan_is_the_one_named_for_it_else_the_first_turning()
    {
        Assert.Equal(1150, HardwareSensors.CpuFanSpeed([S("Fan #1", "Fan", "/lpc/nct6798d", 800), S("CPU Fan", "Fan", "/lpc/nct6798d", 1150), S("GPU Fan", "Fan", "/gpu-amd/0", 1500)]));
        Assert.Equal(800, HardwareSensors.CpuFanSpeed([S("Fan #1", "Fan", "/lpc/nct6798d", 0), S("Fan #2", "Fan", "/lpc/nct6798d", 800)]));
        Assert.Null(HardwareSensors.CpuFanSpeed([S("GPU Fan", "Fan", "/gpu-amd/0", 1500)]));
        Assert.Equal(1500, HardwareSensors.GpuFanSpeed([S("GPU Fan", "Fan", "/gpu-amd/0", 1500)]));
    }
}
