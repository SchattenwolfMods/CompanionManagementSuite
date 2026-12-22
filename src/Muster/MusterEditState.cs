using System;

namespace CompanionSuite.Muster
{
    /// <summary>
    /// What the muster window has to remember to decide two things: whether switching mode converts the plan on screen,
    /// and whether Done has anything to store. Switching mode or browsing cultures is never an edit by itself.
    /// </summary>
    public sealed class MusterEditState
    {
        // Set by a real edit (row stepper, weight, preset load).
        private bool _edited;

        // Which side changed since shares and per-troop counts were last converted into each other. Only a changed
        // side overwrites the other, so switching there and back without an edit changes nothing.
        private bool _troopsChanged;
        private bool _sharesChanged;

        private string _openedCultureId = string.Empty;
        private string _syncedCultureId = string.Empty;

        /// <summary>Per-troop counts are newer than the weights.</summary>
        public bool ShouldDeriveShares
        {
            get { return _troopsChanged; }
        }

        /// <summary>
        /// The window opened showing <paramref name="cultureId"/>. The side of a stored plan's mode is newer than the
        /// other one; without a stored plan neither is.
        /// </summary>
        public void Open(string cultureId, bool hasStoredPlan, bool sharesMode)
        {
            _edited = false;
            _sharesChanged = hasStoredPlan && sharesMode;
            _troopsChanged = hasStoredPlan && !sharesMode;
            _openedCultureId = cultureId;
            _syncedCultureId = cultureId;
        }

        public void EditShares()
        {
            _sharesChanged = true;
            _edited = true;
        }

        public void EditTroops()
        {
            _troopsChanged = true;
            _edited = true;
        }

        /// <summary>A loaded preset replaces its side, so the other side must not overwrite it.</summary>
        public void LoadShares()
        {
            _troopsChanged = false;
            EditShares();
        }

        /// <inheritdoc cref="LoadShares"/>
        public void LoadTroops()
        {
            _sharesChanged = false;
            EditTroops();
        }

        /// <summary>
        /// The weights have to be copied into the per-troop counts: they changed, or they resolve for another culture
        /// than the last conversion did (never over per-troop counts that are newer than the weights).
        /// </summary>
        public bool ShouldCopyTroops(string cultureId)
        {
            return _sharesChanged
                || (!_troopsChanged && !string.Equals(cultureId, _syncedCultureId, StringComparison.Ordinal));
        }

        /// <summary>One side was converted into the other for <paramref name="cultureId"/>.</summary>
        public void Synced(string cultureId)
        {
            _troopsChanged = false;
            _sharesChanged = false;
            _syncedCultureId = cultureId;
        }

        /// <summary>
        /// Done has something to store. Shares are stored with their culture, so non-empty weights shown for another
        /// culture than at opening count; per troop, browsing cultures does not.
        /// </summary>
        public bool HasChanges(bool sharesMode, string cultureId, bool hasWeights)
        {
            return _edited
                || (sharesMode && hasWeights && !string.Equals(cultureId, _openedCultureId, StringComparison.Ordinal));
        }
    }
}
