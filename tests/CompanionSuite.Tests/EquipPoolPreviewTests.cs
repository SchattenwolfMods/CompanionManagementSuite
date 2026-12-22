using CompanionSuite.Allowance;
using Xunit;

namespace CompanionSuite.Tests
{
    /// <summary>The numbers and the kind of the pool live line (T-0707 S4): P = 0 is off, N = 0 is "0 heroes", else N x M.</summary>
    public class EquipPoolPreviewTests
    {
        [Fact]
        public void Normal_case_splits_the_pool_equally()
        {
            var preview = new EquipPoolPreview(10, 7000, 3);
            Assert.Equal(PoolLineKind.PerWeek, preview.Kind);
            Assert.Equal(700, preview.Pool);
            Assert.Equal(3, preview.Recipients);
            Assert.Equal(233, preview.Share);
        }

        [Fact]
        public void No_recipients_reads_zero_heroes_without_dividing()
        {
            var preview = new EquipPoolPreview(10, 7000, 0);
            Assert.Equal(PoolLineKind.NoHeroes, preview.Kind);
            Assert.Equal(700, preview.Pool);
            Assert.Equal(0, preview.Share);
        }

        [Theory]
        [InlineData(0, 7000, 4)]
        [InlineData(0, 7000, 0)]
        [InlineData(-5, 7000, 4)]
        public void Zero_percent_reads_off_whatever_the_head_count(int percent, int basis, int recipients)
        {
            var preview = new EquipPoolPreview(percent, basis, recipients);
            Assert.Equal(PoolLineKind.Off, preview.Kind);
            Assert.Equal(0, preview.Pool);
            Assert.Equal(0, preview.Share);
        }

        [Fact]
        public void Income_at_or_below_zero_gives_an_empty_pool_but_still_a_per_week_line()
        {
            var preview = new EquipPoolPreview(10, -300, 2);
            Assert.Equal(PoolLineKind.PerWeek, preview.Kind);
            Assert.Equal(0, preview.Share);
        }

        [Fact]
        public void Percent_is_clamped_to_the_maximum()
        {
            Assert.Equal(EquipPool.MaxPercent, new EquipPoolPreview(99, 1000, 1).Percent);
        }
    }
}
