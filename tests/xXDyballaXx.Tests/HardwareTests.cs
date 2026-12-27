using xXDyballaXx.Core;

namespace xXDyballaXx.Tests;

public class HardwareTests
{
    static HardwareInfo Hw(double ram = 32, long free = 50, bool? hvci = false) =>
        new("CPU", 6, 12, ram, "", "GPU", "", "Windows 11", [new("C:", 100, free, true)], false, hvci);

    [Fact]
    public void PC_sem_problemas_nao_recebe_recomendacoes() =>
        Assert.Empty(RecommendationEngine.For(Hw(), [new("M", 1920, 1080, 144, 144)], 2, 0));

    [Fact]
    public void Recomenda_apenas_o_que_foi_detectado()
    {
        var r = RecommendationEngine.For(Hw(16, 5, true), [new("M", 1920, 1080, 60, 144)], 6, 2L << 30);
        Assert.Equal(6, r.Count);
        Assert.Contains(r, x => x.Description.Contains("144 Hz"));
    }

    [Theory]
    [InlineData(59, 60, false)]
    [InlineData(60, 144, true)]
    [InlineData(144, 144, false)]
    public void Detecta_taxa_abaixo_do_maximo(int cur, int max, bool below) => Assert.Equal(below, new DisplayInfo("M", 1, 1, cur, max).BelowMaximum);

    [Fact]
    public void Medicao_ausente_nunca_vira_numero_inventado()
    {
        var now = DateTime.Now;
        var rows = MeasurementService.Compare(new() { Before = new(now, null, 4L << 30, 200, 10L << 30), After = new(now, null, 3L << 30, 180, 12L << 30) });
        Assert.Equal(("não disponível", "—"), (rows[0].Before, rows[0].Difference));
        Assert.Equal("-1,0 GB", rows[1].Difference);
        Assert.Equal("-20", rows[2].Difference);
        Assert.Equal("+2,0 GB", rows[3].Difference);
        Assert.All(MeasurementService.Compare(new()), r => Assert.Equal("—", r.Difference));
    }

    [Fact]
    public void Leitura_real_do_uso_fica_em_limites_validos()
    {
        var u = new LiveUsage();
        u.Sample(); Thread.Sleep(200);
        var s = u.Sample();
        Assert.InRange(s.Cpu, 0, 100);
        Assert.InRange(s.MemoryUsed, 1, s.MemoryTotal);
    }
}
