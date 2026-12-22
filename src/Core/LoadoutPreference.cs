using System;
using System.Collections.Generic;
using CompanionSuite.Equip;

namespace CompanionSuite.Core
{
    /// <summary>Wanted melee style. The numeric values are persisted.</summary>
    public enum MeleeStyle
    {
        Auto = 0,
        OneHandedShield = 1,
        TwoHanded = 2,
    }

    /// <summary>Whether a polearm is wanted. The numeric values are persisted.</summary>
    public enum PolearmPreference
    {
        Auto = 0,
        Yes = 1,
        No = 2,
    }

    /// <summary>Wanted armor weight band. The numeric values are persisted and ordered light to heavy.</summary>
    public enum ArmorWeight
    {
        Auto = 0,
        Light = 1,
        Medium = 2,
        Heavy = 3,
    }

    /// <summary>
    /// What the player states about a hero's gear on top of the combat role (G3). Three independent axes;
    /// <see cref="Default"/> (all Auto) changes nothing. Immutable.
    /// </summary>
    public sealed class LoadoutPreference
    {
        public static readonly LoadoutPreference Default =
            new LoadoutPreference(MeleeStyle.Auto, PolearmPreference.Auto, ArmorWeight.Auto);

        private static readonly EquipSlot[] BandedSlots =
        {
            EquipSlot.Head, EquipSlot.Body, EquipSlot.Leg, EquipSlot.Gloves, EquipSlot.Cape,
        };

        public LoadoutPreference(MeleeStyle melee, PolearmPreference polearm, ArmorWeight armor)
        {
            Melee = melee;
            Polearm = polearm;
            Armor = armor;
        }

        public MeleeStyle Melee { get; }

        public PolearmPreference Polearm { get; }

        public ArmorWeight Armor { get; }

        public bool IsDefault
        {
            get { return Melee == MeleeStyle.Auto && Polearm == PolearmPreference.Auto && Armor == ArmorWeight.Auto; }
        }

        /// <summary>Reads persisted ints; a value this version does not know reads as Auto.</summary>
        public static LoadoutPreference FromStored(int melee, int polearm, int armor)
        {
            return new LoadoutPreference(
                Enum.IsDefined(typeof(MeleeStyle), melee) ? (MeleeStyle)melee : MeleeStyle.Auto,
                Enum.IsDefined(typeof(PolearmPreference), polearm) ? (PolearmPreference)polearm : PolearmPreference.Auto,
                Enum.IsDefined(typeof(ArmorWeight), armor) ? (ArmorWeight)armor : ArmorWeight.Auto);
        }

        /// <summary>The weight band of a piece (upper bounds inclusive); Auto for anything without bands.</summary>
        public static ArmorWeight BandOf(ItemCategory category, float weight)
        {
            switch (category)
            {
                case ItemCategory.BodyArmor:
                    return Band(weight, 8f, 18f);
                case ItemCategory.HeadArmor:
                    return Band(weight, 1.5f, 3f);
                case ItemCategory.LegArmor:
                    return Band(weight, 1f, 2f);
                case ItemCategory.HandArmor:
                    return Band(weight, 0.7f, 1.4f);
                case ItemCategory.Cape:
                    return Band(weight, 2f, 5f);
                default:
                    return ArmorWeight.Auto;
            }
        }

        /// <summary>Number of bands between the item and the wanted band (0 to 2); 0 for Auto, mount and harness.</summary>
        public int ArmorDistance(ItemView item)
        {
            ArmorWeight band = BandOf(item.Category, item.Weight);
            if (Armor == ArmorWeight.Auto || band == ArmorWeight.Auto)
            {
                return 0;
            }

            return Math.Abs((int)band - (int)Armor);
        }

        /// <summary>One proof log reason per armor slot whose piece is outside the wanted band.</summary>
        public IReadOnlyList<string> ArmorNotes(IReadOnlyDictionary<EquipSlot, ItemView> pieces)
        {
            var notes = new List<string>();
            foreach (EquipSlot slot in BandedSlots)
            {
                ItemView piece;
                if (pieces.TryGetValue(slot, out piece) && ArmorDistance(piece) > 0)
                {
                    notes.Add("no " + Lower(Armor) + " " + slot.ToString().ToLowerInvariant() + " armor, using "
                        + Lower(BandOf(piece.Category, piece.Weight)));
                }
            }

            return notes;
        }

        /// <summary>The axes as written to the proof log.</summary>
        public string Describe()
        {
            return "melee=" + Melee + ", polearm=" + Polearm + ", armor=" + Armor;
        }

        private static string Lower(ArmorWeight weight)
        {
            return weight.ToString().ToLowerInvariant();
        }

        private static ArmorWeight Band(float weight, float lightMax, float mediumMax)
        {
            if (weight <= lightMax)
            {
                return ArmorWeight.Light;
            }

            return weight <= mediumMax ? ArmorWeight.Medium : ArmorWeight.Heavy;
        }
    }
}
