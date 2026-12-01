using System.Linq;
using CLSR.Simulation;

namespace CLSR.Offline.Tests
{
    /// <summary>The v16 alternative mode's packaged data, replay, aggregation and message checks.</summary>
    public static class CedarV16Tests
    {
        [Test]
        public static void CedarV16PackagedDataMatchesReferenceTargets()
        {
            var results = CedarV16Checks.Run(Scenarios.Cedar());
            var failed = results.Where(r => !r.Ok).Select(r => r.ToString()).ToList();
            Assert.True(failed.Count == 0, string.Join("\n", failed));
        }

        [Test]
        public static void CedarV16FieldLeavesTheStandardScenarioUntouched()
        {
            ScenarioSpec cedar = Scenarios.Cedar();
            CedarV16.Derive(cedar, 6);
            Assert.Equal(10, cedar.TotalPoints, "authored pool");
            Assert.Equal(1, cedar.Reports.Count, "authored day-1 report");
        }
    }
}
