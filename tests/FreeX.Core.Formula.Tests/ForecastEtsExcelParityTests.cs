using FreeX.Core.Formula;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

public sealed class ForecastEtsExcelParityTests
{
    private readonly FormulaEvaluator _eval = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Excel ETS parity");

    private double Num(string formula) => Assert.IsType<NumberValue>(_eval.Evaluate(formula, _sheet)).Value;

    private void FillPeriod12Sine(int cycles)
    {
        int count = 12 * cycles;
        for (int t = 0; t < count; t++)
        {
            _sheet.SetCell(new CellAddress(_sheet.Id, (uint)(t + 1), 1), new NumberValue(t + 1));
            _sheet.SetCell(new CellAddress(_sheet.Id, (uint)(t + 1), 2), new NumberValue(Math.Sin(2 * Math.PI * t / 12)));
        }
    }

    [Fact]
    public void TimelineStartingAtZeroMatchesMicrosoftExcel()
    {
        Assert.Equal(40, Num("=FORECAST.ETS(3,{10,20,30},{0,1,2},0)"), 8);
        Assert.Equal(0, Num("=FORECAST.ETS.CONFINT(3,{10,20,30},{0,1,2})"), 8);
        Assert.Equal(0, Num("=FORECAST.ETS.SEASONALITY({10,20,30},{0,1,2})"), 8);
        Assert.Equal(0.9, Num("=FORECAST.ETS.STAT({10,20,30},{0,1,2},1)"), 8);
        Assert.Equal(0.001, Num("=FORECAST.ETS.STAT({10,20,30},{0,1,2},2)"), 8);
        Assert.InRange(Num("=FORECAST.ETS.STAT({10,20,30},{0,1,2},3)"), Math.BitIncrement(1d) - 1d - 1e-18, Math.BitIncrement(1d) - 1d + 1e-18);
    }

    [Fact]
    public void AutomaticSeasonalityNeedsThreeCompletePeriod12CyclesLikeExcel()
    {
        FillPeriod12Sine(2);
        Assert.Equal(0, Num("=FORECAST.ETS.SEASONALITY(B1:B24,A1:A24)"));

        FillPeriod12Sine(3);
        Assert.Equal(12, Num("=FORECAST.ETS.SEASONALITY(B1:B36,A1:A36)"));
    }

    [Fact]
    public void ExplicitAggregationCodesMatchMicrosoftExcel()
    {
        Assert.Equal(14, Num("=FORECAST.ETS(3,{4,8,10},{1,1,2},0)"), 8);
        Assert.Equal(14, Num("=FORECAST.ETS(3,{4,8,10},{1,1,2},0,1,1)"), 8);
        Assert.Equal(0, Num("=FORECAST.ETS(3,{4,8,10},{1,1,2},0,1,2)"), 8);
        Assert.Equal(0, Num("=FORECAST.ETS(3,{4,8,10},{1,1,2},0,1,3)"), 8);
        Assert.Equal(12, Num("=FORECAST.ETS(3,{4,8,10},{1,1,2},0,1,4)"), 8);
        Assert.Equal(14, Num("=FORECAST.ETS(3,{4,8,10},{1,1,2},0,1,5)"), 8);
        Assert.Equal(16, Num("=FORECAST.ETS(3,{4,8,10},{1,1,2},0,1,6)"), 8);
        Assert.Equal(8, Num("=FORECAST.ETS(3,{4,8,10},{1,1,2},0,1,7)"), 8);
        Assert.Equal(ErrorValue.Num, _eval.Evaluate("=FORECAST.ETS(3,{4,8,10},{1,1,2},0,1,0)", _sheet));
    }

    [Fact]
    public void LinearSeriesSmoothingParameterTieMatchesMicrosoftExcel()
    {
        Assert.Equal(0.9, Num("=FORECAST.ETS.STAT({10,20,30,40},{1,2,3,4},1,0)"), 8);
        Assert.Equal(0.001, Num("=FORECAST.ETS.STAT({10,20,30,40},{1,2,3,4},2,0)"), 8);
        Assert.InRange(Num("=FORECAST.ETS.STAT({10,20,30,40},{1,2,3,4},3,0)"), Math.BitIncrement(1d) - 1d - 1e-18, Math.BitIncrement(1d) - 1d + 1e-18);
    }
}
