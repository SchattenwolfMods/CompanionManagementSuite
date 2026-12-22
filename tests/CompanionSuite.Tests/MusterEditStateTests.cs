using CompanionSuite.Muster;
using Xunit;

namespace CompanionSuite.Tests
{
    public class MusterEditStateTests
    {
        private const string A = "empire";
        private const string B = "sturgia";

        private static MusterEditState OpenTroops()
        {
            var state = new MusterEditState();
            state.Open(A, true, false);
            return state;
        }

        [Fact]
        public void BrowsingCulturesInSharesAndBack_KeepsPerTroopCounts()
        {
            MusterEditState state = OpenTroops();
            Assert.True(state.ShouldDeriveShares);
            state.Synced(A);

            // Next culture, previous culture: the window shows A again.
            Assert.False(state.ShouldCopyTroops(A));
        }

        [Fact]
        public void PerTroopFromAnotherCulture_CopiesTheShares()
        {
            MusterEditState state = OpenTroops();
            state.Synced(A);

            Assert.True(state.ShouldCopyTroops(B));
        }

        [Fact]
        public void AnotherCulture_DoesNotOverwriteNewerPerTroopCounts()
        {
            MusterEditState state = OpenTroops();
            state.Synced(A);
            state.EditTroops();

            Assert.False(state.ShouldCopyTroops(B));
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void SwitchingModeAlone_IsNoChange(bool openedShares, bool activeShares)
        {
            var state = new MusterEditState();
            state.Open(A, true, openedShares);
            state.Synced(A);

            Assert.False(state.HasChanges(activeShares, A, true));
        }

        [Fact]
        public void Edits_AreChangesInBothModes()
        {
            MusterEditState weights = OpenTroops();
            weights.EditShares();
            Assert.True(weights.HasChanges(false, A, true));
            Assert.True(weights.ShouldCopyTroops(A));

            MusterEditState counts = OpenTroops();
            counts.EditTroops();
            Assert.True(counts.HasChanges(true, A, false));
        }

        [Fact]
        public void Culture_CountsOnlyForNonEmptyShares()
        {
            MusterEditState state = OpenTroops();

            Assert.True(state.HasChanges(true, B, true));
            Assert.False(state.HasChanges(true, B, false));
            Assert.False(state.HasChanges(false, B, true));
        }

        [Fact]
        public void LoadedSharesPreset_IsNotReplacedByDerivedShares()
        {
            MusterEditState state = OpenTroops();
            state.LoadShares();

            Assert.False(state.ShouldDeriveShares);
            Assert.True(state.ShouldCopyTroops(A));
            Assert.True(state.HasChanges(true, A, true));
        }

        [Fact]
        public void LoadedTroopPreset_IsNotReplacedByCopiedShares()
        {
            var state = new MusterEditState();
            state.Open(A, true, true);
            state.LoadTroops();

            Assert.False(state.ShouldCopyTroops(B));
            Assert.True(state.ShouldDeriveShares);
        }

        [Fact]
        public void NewPlan_HasNothingToConvertOrStore()
        {
            var state = new MusterEditState();
            state.Open(A, false, true);

            Assert.False(state.ShouldDeriveShares);
            Assert.False(state.ShouldCopyTroops(A));
            Assert.False(state.HasChanges(true, A, false));
        }
    }
}
