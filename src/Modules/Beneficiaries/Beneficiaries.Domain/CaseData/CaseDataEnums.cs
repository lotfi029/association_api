namespace Beneficiaries.Domain.CaseData;

// FC A2 (schema v5 §6): append only; the Arabic labels are in CaseDataLabels.

internal enum DwellingType : byte { Apartment = 1, House = 2, Hut = 3 }

internal enum HousingTenure : byte { Owned = 1, Rented = 2, Inherited = 3, StateLand = 4, Shared = 5 }

internal enum BathroomKind : byte { Private = 1, Shared = 2, None = 3 }

internal enum RoofKind : byte { Concrete = 1, Wood = 2, Reed = 3, None = 4 }

internal enum WallsKind : byte { RedBrick = 1, Block = 2, Plastered = 3 }

internal enum FlooringKind : byte { Ceramic = 1, Tiles = 2, Cement = 3, Mud = 4 }

internal enum PaintKind : byte { Full = 1, PlasterOnly = 2, None = 3 }

internal enum HousingCondition : byte { Excellent = 1, Good = 2, Modest = 3, VeryPoor = 4 }

internal enum ResearcherOpinion : byte { Deserving = 1, NotDeserving = 2, NeedsCompletion = 3 }

internal static class CaseDataLabels
{
    public static string Ar<TEnum>(TEnum? value)
        where TEnum : struct, Enum => value is null ? "—" : Ar(value.Value);

    public static string Ar<TEnum>(TEnum value)
        where TEnum : struct, Enum => value switch
        {
            DwellingType.Apartment => "شقة",
            DwellingType.House => "منزل",
            DwellingType.Hut => "عشة",
            HousingTenure.Owned => "ملك",
            HousingTenure.Rented => "إيجار",
            HousingTenure.Inherited => "ورثة",
            HousingTenure.StateLand => "أملاك دولة",
            HousingTenure.Shared => "مشترك",
            BathroomKind.Private => "مستقل",
            BathroomKind.Shared => "مشترك",
            BathroomKind.None => "لا يوجد",
            RoofKind.Concrete => "خرسانة",
            RoofKind.Wood => "خشب",
            RoofKind.Reed => "بوص",
            RoofKind.None => "بدون",
            WallsKind.RedBrick => "طوب أحمر",
            WallsKind.Block => "بلوك",
            WallsKind.Plastered => "محارة",
            FlooringKind.Ceramic => "سيراميك",
            FlooringKind.Tiles => "بلاط",
            FlooringKind.Cement => "أسمنت",
            FlooringKind.Mud => "طين",
            PaintKind.Full => "دهان كامل",
            PaintKind.PlasterOnly => "محارة فقط",
            PaintKind.None => "بدون",
            HousingCondition.Excellent => "ممتاز",
            HousingCondition.Good => "جيد",
            HousingCondition.Modest => "متواضع",
            HousingCondition.VeryPoor => "رديء جداً",
            ResearcherOpinion.Deserving => "تستحق",
            ResearcherOpinion.NotDeserving => "لا تستحق",
            ResearcherOpinion.NeedsCompletion => "تحتاج استكمال",
            _ => value.ToString(),
        };
}
