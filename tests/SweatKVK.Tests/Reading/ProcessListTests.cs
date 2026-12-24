using System.Drawing;
using System.Windows.Forms;
using SweatKVK;
using Xunit;

public class ProcessListTests
{
    [Fact]
    public void ScanFindsPrograms() => Assert.NotNull(ProcessList.Scan().KovaaksIds());

    [Fact]
    public void RecognisesOnlyKovaaks() => Assert.Equal(new uint[] { 7 },
        new ProcessList(new[] { (7u, "FPSAimTrainer-Win64-Shipping.exe"), (8u, "VALORANT.exe") }).KovaaksIds());
}
