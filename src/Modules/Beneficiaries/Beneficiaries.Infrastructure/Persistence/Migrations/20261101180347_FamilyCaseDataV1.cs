using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class FamilyCaseDataV1 : Migration
{
    private const string SeedSql = """
-- A3 (schema v5 §4): the need numbers NED_000001 (raw, like ben_number_seq - read through DocumentNumbering).
CREATE SEQUENCE IF NOT EXISTS ben.need_number_seq START 1;

INSERT INTO ben."Governorates" ("Id", "NameAr", "Code", "SortOrder", "IsActive", "CreatedAtUtc")
SELECT v.id, v.name, v.code, v.sort, true, now() AT TIME ZONE 'UTC' FROM (VALUES
  ('0f1c0201-0000-7000-8000-000000000001'::uuid, 'القاهرة', '01', 1),
  ('0f1c0201-0000-7000-8000-000000000002'::uuid, 'الإسكندرية', '02', 2),
  ('0f1c0201-0000-7000-8000-000000000003'::uuid, 'بورسعيد', '03', 3),
  ('0f1c0201-0000-7000-8000-000000000004'::uuid, 'السويس', '04', 4),
  ('0f1c0201-0000-7000-8000-000000000005'::uuid, 'دمياط', '11', 5),
  ('0f1c0201-0000-7000-8000-000000000006'::uuid, 'الدقهلية', '12', 6),
  ('0f1c0201-0000-7000-8000-000000000007'::uuid, 'الشرقية', '13', 7),
  ('0f1c0201-0000-7000-8000-000000000008'::uuid, 'القليوبية', '14', 8),
  ('0f1c0201-0000-7000-8000-000000000009'::uuid, 'كفر الشيخ', '15', 9),
  ('0f1c0201-0000-7000-8000-00000000000a'::uuid, 'الغربية', '16', 10),
  ('0f1c0201-0000-7000-8000-00000000000b'::uuid, 'المنوفية', '17', 11),
  ('0f1c0201-0000-7000-8000-00000000000c'::uuid, 'البحيرة', '18', 12),
  ('0f1c0201-0000-7000-8000-00000000000d'::uuid, 'الإسماعيلية', '19', 13),
  ('0f1c0201-0000-7000-8000-00000000000e'::uuid, 'الجيزة', '21', 14),
  ('0f1c0201-0000-7000-8000-00000000000f'::uuid, 'بني سويف', '22', 15),
  ('0f1c0201-0000-7000-8000-000000000010'::uuid, 'الفيوم', '23', 16),
  ('0f1c0201-0000-7000-8000-000000000011'::uuid, 'المنيا', '24', 17),
  ('0f1c0201-0000-7000-8000-000000000012'::uuid, 'أسيوط', '25', 18),
  ('0f1c0201-0000-7000-8000-000000000013'::uuid, 'سوهاج', '26', 19),
  ('0f1c0201-0000-7000-8000-000000000014'::uuid, 'قنا', '27', 20),
  ('0f1c0201-0000-7000-8000-000000000015'::uuid, 'أسوان', '28', 21),
  ('0f1c0201-0000-7000-8000-000000000016'::uuid, 'الأقصر', '29', 22),
  ('0f1c0201-0000-7000-8000-000000000017'::uuid, 'البحر الأحمر', '31', 23),
  ('0f1c0201-0000-7000-8000-000000000018'::uuid, 'الوادي الجديد', '32', 24),
  ('0f1c0201-0000-7000-8000-000000000019'::uuid, 'مطروح', '33', 25),
  ('0f1c0201-0000-7000-8000-00000000001a'::uuid, 'شمال سيناء', '34', 26),
  ('0f1c0201-0000-7000-8000-00000000001b'::uuid, 'جنوب سيناء', '35', 27)) AS v(id, name, code, sort)
ON CONFLICT DO NOTHING;

INSERT INTO ben."IncomeTypes" ("Id", "NameAr", "SortOrder", "IsActive", "CreatedAtUtc")
SELECT v.id, v.name, v.sort, true, now() AT TIME ZONE 'UTC' FROM (VALUES
  ('0f1c0202-0000-7000-8000-000000000001'::uuid, 'عمل الأب (الزوج)', 1),
  ('0f1c0202-0000-7000-8000-000000000002'::uuid, 'عمل الأم (الزوجة)', 2),
  ('0f1c0202-0000-7000-8000-000000000003'::uuid, 'عمل الأبناء', 3),
  ('0f1c0202-0000-7000-8000-000000000004'::uuid, 'معاش شئون / تضامن اجتماعي', 4),
  ('0f1c0202-0000-7000-8000-000000000005'::uuid, 'معاش تأمينات', 5),
  ('0f1c0202-0000-7000-8000-000000000006'::uuid, 'جمعية خيرية / زكاة', 6),
  ('0f1c0202-0000-7000-8000-000000000007'::uuid, 'مشروع / مواشي / أراضي', 7)) AS v(id, name, sort)
ON CONFLICT DO NOTHING;

INSERT INTO ben."ExpenseTypes" ("Id", "NameAr", "SortOrder", "IsActive", "CreatedAtUtc")
SELECT v.id, v.name, v.sort, true, now() AT TIME ZONE 'UTC' FROM (VALUES
  ('0f1c0203-0000-7000-8000-000000000001'::uuid, 'إيجار / كهرباء / مياه / غاز / صرف', 1),
  ('0f1c0203-0000-7000-8000-000000000002'::uuid, 'مصاريف مدارس / حضانة / دروس', 2),
  ('0f1c0203-0000-7000-8000-000000000003'::uuid, 'كشف طبي / علاج / تحاليل / أشعة', 3),
  ('0f1c0203-0000-7000-8000-000000000004'::uuid, 'انتقالات مرضية / جلسات', 4),
  ('0f1c0203-0000-7000-8000-000000000005'::uuid, 'ديون / أقساط شهرية', 5),
  ('0f1c0203-0000-7000-8000-000000000006'::uuid, 'مصاريف معيشة أخرى', 6)) AS v(id, name, sort)
ON CONFLICT DO NOTHING;

INSERT INTO ben."DocumentTypes" ("Id", "NameAr", "SortOrder", "IsActive", "CreatedAtUtc")
SELECT v.id, v.name, v.sort, true, now() AT TIME ZONE 'UTC' FROM (VALUES
  ('0f1c0204-0000-7000-8000-000000000001'::uuid, 'تقرير طبي', 1),
  ('0f1c0204-0000-7000-8000-000000000002'::uuid, 'روشتة', 2),
  ('0f1c0204-0000-7000-8000-000000000003'::uuid, 'تحاليل / أشعة', 3),
  ('0f1c0204-0000-7000-8000-000000000004'::uuid, 'فاتورة', 4),
  ('0f1c0204-0000-7000-8000-000000000005'::uuid, 'عرض سعر', 5),
  ('0f1c0204-0000-7000-8000-000000000006'::uuid, 'قسيمة زواج / عقد', 6),
  ('0f1c0204-0000-7000-8000-000000000007'::uuid, 'شهادة قيد مدرسي', 7),
  ('0f1c0204-0000-7000-8000-000000000008'::uuid, 'أخرى', 8)) AS v(id, name, sort)
ON CONFLICT DO NOTHING;

INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001000000'::uuid, NULL, 'طبي', 1, 2, true, NULL, NULL, false, NULL, NULL, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001010000'::uuid, '0f1c0205-0000-7000-8000-000001000000'::uuid, 'باطنة', 2, NULL, false, NULL, NULL, false, NULL, NULL, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001010100'::uuid, '0f1c0205-0000-7000-8000-000001010000'::uuid, 'علاج', 3, NULL, false, NULL, NULL, true, 'علبة', NULL, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001010200'::uuid, '0f1c0205-0000-7000-8000-000001010000'::uuid, 'متابعة مرض مزمن', 3, NULL, false, NULL, NULL, true, 'شهر', NULL, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001010300'::uuid, '0f1c0205-0000-7000-8000-000001010000'::uuid, 'عملية', 3, NULL, false, NULL, NULL, true, 'عملية', NULL, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001010400'::uuid, '0f1c0205-0000-7000-8000-000001010000'::uuid, 'أشعة وتحاليل', 3, NULL, false, NULL, NULL, true, 'مرة', NULL, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001010500'::uuid, '0f1c0205-0000-7000-8000-000001010000'::uuid, 'جلسات', 3, NULL, false, NULL, NULL, true, 'جلسة', NULL, 5, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001010600'::uuid, '0f1c0205-0000-7000-8000-000001010000'::uuid, 'أجهزة طبية', 3, NULL, false, NULL, NULL, true, 'قطعة', NULL, 6, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001020000'::uuid, '0f1c0205-0000-7000-8000-000001000000'::uuid, 'قلب', 2, NULL, false, NULL, NULL, false, NULL, NULL, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001020100'::uuid, '0f1c0205-0000-7000-8000-000001020000'::uuid, 'علاج', 3, NULL, false, NULL, NULL, true, 'علبة', NULL, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001020200'::uuid, '0f1c0205-0000-7000-8000-000001020000'::uuid, 'متابعة مرض مزمن', 3, NULL, false, NULL, NULL, true, 'شهر', NULL, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001020300'::uuid, '0f1c0205-0000-7000-8000-000001020000'::uuid, 'عملية', 3, NULL, false, NULL, NULL, true, 'عملية', NULL, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001020400'::uuid, '0f1c0205-0000-7000-8000-000001020000'::uuid, 'أشعة وتحاليل', 3, NULL, false, NULL, NULL, true, 'مرة', NULL, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001020500'::uuid, '0f1c0205-0000-7000-8000-000001020000'::uuid, 'جلسات', 3, NULL, false, NULL, NULL, true, 'جلسة', NULL, 5, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001020600'::uuid, '0f1c0205-0000-7000-8000-000001020000'::uuid, 'أجهزة طبية', 3, NULL, false, NULL, NULL, true, 'قطعة', NULL, 6, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001030000'::uuid, '0f1c0205-0000-7000-8000-000001000000'::uuid, 'عظام', 2, NULL, false, NULL, NULL, false, NULL, NULL, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001030100'::uuid, '0f1c0205-0000-7000-8000-000001030000'::uuid, 'علاج', 3, NULL, false, NULL, NULL, true, 'علبة', NULL, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001030200'::uuid, '0f1c0205-0000-7000-8000-000001030000'::uuid, 'متابعة مرض مزمن', 3, NULL, false, NULL, NULL, true, 'شهر', NULL, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001030300'::uuid, '0f1c0205-0000-7000-8000-000001030000'::uuid, 'عملية', 3, NULL, false, NULL, NULL, true, 'عملية', NULL, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001030400'::uuid, '0f1c0205-0000-7000-8000-000001030000'::uuid, 'أشعة وتحاليل', 3, NULL, false, NULL, NULL, true, 'مرة', NULL, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001030500'::uuid, '0f1c0205-0000-7000-8000-000001030000'::uuid, 'جلسات', 3, NULL, false, NULL, NULL, true, 'جلسة', NULL, 5, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001030600'::uuid, '0f1c0205-0000-7000-8000-000001030000'::uuid, 'أجهزة طبية', 3, NULL, false, NULL, NULL, true, 'قطعة', NULL, 6, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001040000'::uuid, '0f1c0205-0000-7000-8000-000001000000'::uuid, 'مخ وأعصاب', 2, NULL, false, NULL, NULL, false, NULL, NULL, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001040100'::uuid, '0f1c0205-0000-7000-8000-000001040000'::uuid, 'علاج', 3, NULL, false, NULL, NULL, true, 'علبة', NULL, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001040200'::uuid, '0f1c0205-0000-7000-8000-000001040000'::uuid, 'متابعة مرض مزمن', 3, NULL, false, NULL, NULL, true, 'شهر', NULL, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001040300'::uuid, '0f1c0205-0000-7000-8000-000001040000'::uuid, 'عملية', 3, NULL, false, NULL, NULL, true, 'عملية', NULL, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001040400'::uuid, '0f1c0205-0000-7000-8000-000001040000'::uuid, 'أشعة وتحاليل', 3, NULL, false, NULL, NULL, true, 'مرة', NULL, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001040500'::uuid, '0f1c0205-0000-7000-8000-000001040000'::uuid, 'جلسات', 3, NULL, false, NULL, NULL, true, 'جلسة', NULL, 5, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001040600'::uuid, '0f1c0205-0000-7000-8000-000001040000'::uuid, 'أجهزة طبية', 3, NULL, false, NULL, NULL, true, 'قطعة', NULL, 6, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001050000'::uuid, '0f1c0205-0000-7000-8000-000001000000'::uuid, 'أورام', 2, NULL, false, NULL, NULL, false, NULL, NULL, 5, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001050100'::uuid, '0f1c0205-0000-7000-8000-000001050000'::uuid, 'علاج', 3, NULL, false, NULL, NULL, true, 'علبة', NULL, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001050200'::uuid, '0f1c0205-0000-7000-8000-000001050000'::uuid, 'متابعة مرض مزمن', 3, NULL, false, NULL, NULL, true, 'شهر', NULL, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001050300'::uuid, '0f1c0205-0000-7000-8000-000001050000'::uuid, 'عملية', 3, NULL, false, NULL, NULL, true, 'عملية', NULL, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001050400'::uuid, '0f1c0205-0000-7000-8000-000001050000'::uuid, 'أشعة وتحاليل', 3, NULL, false, NULL, NULL, true, 'مرة', NULL, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001050500'::uuid, '0f1c0205-0000-7000-8000-000001050000'::uuid, 'جلسات', 3, NULL, false, NULL, NULL, true, 'جلسة', NULL, 5, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001050600'::uuid, '0f1c0205-0000-7000-8000-000001050000'::uuid, 'أجهزة طبية', 3, NULL, false, NULL, NULL, true, 'قطعة', NULL, 6, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001060000'::uuid, '0f1c0205-0000-7000-8000-000001000000'::uuid, 'كلى', 2, NULL, false, NULL, NULL, false, NULL, NULL, 6, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001060100'::uuid, '0f1c0205-0000-7000-8000-000001060000'::uuid, 'علاج', 3, NULL, false, NULL, NULL, true, 'علبة', NULL, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001060200'::uuid, '0f1c0205-0000-7000-8000-000001060000'::uuid, 'متابعة مرض مزمن', 3, NULL, false, NULL, NULL, true, 'شهر', NULL, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001060300'::uuid, '0f1c0205-0000-7000-8000-000001060000'::uuid, 'عملية', 3, NULL, false, NULL, NULL, true, 'عملية', NULL, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001060400'::uuid, '0f1c0205-0000-7000-8000-000001060000'::uuid, 'أشعة وتحاليل', 3, NULL, false, NULL, NULL, true, 'مرة', NULL, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001060500'::uuid, '0f1c0205-0000-7000-8000-000001060000'::uuid, 'جلسات', 3, NULL, false, NULL, NULL, true, 'جلسة', NULL, 5, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001060600'::uuid, '0f1c0205-0000-7000-8000-000001060000'::uuid, 'أجهزة طبية', 3, NULL, false, NULL, NULL, true, 'قطعة', NULL, 6, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001070000'::uuid, '0f1c0205-0000-7000-8000-000001000000'::uuid, 'عيون', 2, NULL, false, NULL, NULL, false, NULL, NULL, 7, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001070100'::uuid, '0f1c0205-0000-7000-8000-000001070000'::uuid, 'علاج', 3, NULL, false, NULL, NULL, true, 'علبة', NULL, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001070200'::uuid, '0f1c0205-0000-7000-8000-000001070000'::uuid, 'متابعة مرض مزمن', 3, NULL, false, NULL, NULL, true, 'شهر', NULL, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001070300'::uuid, '0f1c0205-0000-7000-8000-000001070000'::uuid, 'عملية', 3, NULL, false, NULL, NULL, true, 'عملية', NULL, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001070400'::uuid, '0f1c0205-0000-7000-8000-000001070000'::uuid, 'أشعة وتحاليل', 3, NULL, false, NULL, NULL, true, 'مرة', NULL, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001070500'::uuid, '0f1c0205-0000-7000-8000-000001070000'::uuid, 'جلسات', 3, NULL, false, NULL, NULL, true, 'جلسة', NULL, 5, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001070600'::uuid, '0f1c0205-0000-7000-8000-000001070000'::uuid, 'أجهزة طبية', 3, NULL, false, NULL, NULL, true, 'قطعة', NULL, 6, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001080000'::uuid, '0f1c0205-0000-7000-8000-000001000000'::uuid, 'أطفال', 2, NULL, false, NULL, NULL, false, NULL, NULL, 8, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001080100'::uuid, '0f1c0205-0000-7000-8000-000001080000'::uuid, 'علاج', 3, NULL, false, NULL, NULL, true, 'علبة', NULL, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001080200'::uuid, '0f1c0205-0000-7000-8000-000001080000'::uuid, 'متابعة مرض مزمن', 3, NULL, false, NULL, NULL, true, 'شهر', NULL, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001080300'::uuid, '0f1c0205-0000-7000-8000-000001080000'::uuid, 'عملية', 3, NULL, false, NULL, NULL, true, 'عملية', NULL, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001080400'::uuid, '0f1c0205-0000-7000-8000-000001080000'::uuid, 'أشعة وتحاليل', 3, NULL, false, NULL, NULL, true, 'مرة', NULL, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001080500'::uuid, '0f1c0205-0000-7000-8000-000001080000'::uuid, 'جلسات', 3, NULL, false, NULL, NULL, true, 'جلسة', NULL, 5, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001080600'::uuid, '0f1c0205-0000-7000-8000-000001080000'::uuid, 'أجهزة طبية', 3, NULL, false, NULL, NULL, true, 'قطعة', NULL, 6, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001090000'::uuid, '0f1c0205-0000-7000-8000-000001000000'::uuid, 'نساء', 2, NULL, false, NULL, NULL, false, NULL, NULL, 9, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001090100'::uuid, '0f1c0205-0000-7000-8000-000001090000'::uuid, 'علاج', 3, NULL, false, NULL, NULL, true, 'علبة', NULL, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001090200'::uuid, '0f1c0205-0000-7000-8000-000001090000'::uuid, 'متابعة مرض مزمن', 3, NULL, false, NULL, NULL, true, 'شهر', NULL, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001090300'::uuid, '0f1c0205-0000-7000-8000-000001090000'::uuid, 'عملية', 3, NULL, false, NULL, NULL, true, 'عملية', NULL, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001090400'::uuid, '0f1c0205-0000-7000-8000-000001090000'::uuid, 'أشعة وتحاليل', 3, NULL, false, NULL, NULL, true, 'مرة', NULL, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001090500'::uuid, '0f1c0205-0000-7000-8000-000001090000'::uuid, 'جلسات', 3, NULL, false, NULL, NULL, true, 'جلسة', NULL, 5, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000001090600'::uuid, '0f1c0205-0000-7000-8000-000001090000'::uuid, 'أجهزة طبية', 3, NULL, false, NULL, NULL, true, 'قطعة', NULL, 6, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-0000010a0000'::uuid, '0f1c0205-0000-7000-8000-000001000000'::uuid, 'جراحة', 2, NULL, false, NULL, NULL, false, NULL, NULL, 10, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-0000010a0100'::uuid, '0f1c0205-0000-7000-8000-0000010a0000'::uuid, 'علاج', 3, NULL, false, NULL, NULL, true, 'علبة', NULL, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-0000010a0200'::uuid, '0f1c0205-0000-7000-8000-0000010a0000'::uuid, 'متابعة مرض مزمن', 3, NULL, false, NULL, NULL, true, 'شهر', NULL, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-0000010a0300'::uuid, '0f1c0205-0000-7000-8000-0000010a0000'::uuid, 'عملية', 3, NULL, false, NULL, NULL, true, 'عملية', NULL, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-0000010a0400'::uuid, '0f1c0205-0000-7000-8000-0000010a0000'::uuid, 'أشعة وتحاليل', 3, NULL, false, NULL, NULL, true, 'مرة', NULL, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-0000010a0500'::uuid, '0f1c0205-0000-7000-8000-0000010a0000'::uuid, 'جلسات', 3, NULL, false, NULL, NULL, true, 'جلسة', NULL, 5, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-0000010a0600'::uuid, '0f1c0205-0000-7000-8000-0000010a0000'::uuid, 'أجهزة طبية', 3, NULL, false, NULL, NULL, true, 'قطعة', NULL, 6, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-0000010b0000'::uuid, '0f1c0205-0000-7000-8000-000001000000'::uuid, 'أخرى', 2, NULL, false, NULL, NULL, false, NULL, NULL, 11, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-0000010b0100'::uuid, '0f1c0205-0000-7000-8000-0000010b0000'::uuid, 'علاج', 3, NULL, false, NULL, NULL, true, 'علبة', NULL, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-0000010b0200'::uuid, '0f1c0205-0000-7000-8000-0000010b0000'::uuid, 'متابعة مرض مزمن', 3, NULL, false, NULL, NULL, true, 'شهر', NULL, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-0000010b0300'::uuid, '0f1c0205-0000-7000-8000-0000010b0000'::uuid, 'عملية', 3, NULL, false, NULL, NULL, true, 'عملية', NULL, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-0000010b0400'::uuid, '0f1c0205-0000-7000-8000-0000010b0000'::uuid, 'أشعة وتحاليل', 3, NULL, false, NULL, NULL, true, 'مرة', NULL, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-0000010b0500'::uuid, '0f1c0205-0000-7000-8000-0000010b0000'::uuid, 'جلسات', 3, NULL, false, NULL, NULL, true, 'جلسة', NULL, 5, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-0000010b0600'::uuid, '0f1c0205-0000-7000-8000-0000010b0000'::uuid, 'أجهزة طبية', 3, NULL, false, NULL, NULL, true, 'قطعة', NULL, 6, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000002000000'::uuid, NULL, 'زواج', 1, 2, false, 16, (SELECT jsonb_agg("Id") FROM ben."SocialStatuses" WHERE "NameAr" = 'أعزب/عزباء'), false, NULL, NULL, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000002010000'::uuid, '0f1c0205-0000-7000-8000-000002000000'::uuid, 'تجهيز عروسة', 2, NULL, false, NULL, NULL, true, 'بند', NULL, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000002020000'::uuid, '0f1c0205-0000-7000-8000-000002000000'::uuid, 'مساعدة زواج', 2, NULL, false, NULL, NULL, true, 'مبلغ', NULL, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000003000000'::uuid, NULL, 'أجهزة', 1, 1, false, NULL, NULL, false, NULL, NULL, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000003010000'::uuid, '0f1c0205-0000-7000-8000-000003000000'::uuid, 'ثلاجة', 2, NULL, false, NULL, NULL, true, 'قطعة', 9000, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000003020000'::uuid, '0f1c0205-0000-7000-8000-000003000000'::uuid, 'غسالة', 2, NULL, false, NULL, NULL, true, 'قطعة', 8000, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000003030000'::uuid, '0f1c0205-0000-7000-8000-000003000000'::uuid, 'بوتاجاز', 2, NULL, false, NULL, NULL, true, 'قطعة', 4500, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000003040000'::uuid, '0f1c0205-0000-7000-8000-000003000000'::uuid, 'فرن', 2, NULL, false, NULL, NULL, true, 'قطعة', 3500, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000004000000'::uuid, NULL, 'نجارة', 1, 1, false, NULL, NULL, false, NULL, NULL, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000004010000'::uuid, '0f1c0205-0000-7000-8000-000004000000'::uuid, 'باب حمام', 2, NULL, false, NULL, NULL, true, 'قطعة', 1800, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000004020000'::uuid, '0f1c0205-0000-7000-8000-000004000000'::uuid, 'باب غرف', 2, NULL, false, NULL, NULL, true, 'قطعة', 2200, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000004030000'::uuid, '0f1c0205-0000-7000-8000-000004000000'::uuid, 'شباك', 2, NULL, false, NULL, NULL, true, 'قطعة', 1500, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000005000000'::uuid, NULL, 'أثاث', 1, 1, false, NULL, NULL, false, NULL, NULL, 5, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000005010000'::uuid, '0f1c0205-0000-7000-8000-000005000000'::uuid, 'مرتبة', 2, NULL, false, NULL, NULL, true, 'قطعة', 1500, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000005020000'::uuid, '0f1c0205-0000-7000-8000-000005000000'::uuid, 'دولاب', 2, NULL, false, NULL, NULL, true, 'قطعة', 5000, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000005030000'::uuid, '0f1c0205-0000-7000-8000-000005000000'::uuid, 'بطانية', 2, NULL, false, NULL, NULL, true, 'قطعة', 400, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000005040000'::uuid, '0f1c0205-0000-7000-8000-000005000000'::uuid, 'أنبوبة', 2, NULL, false, NULL, NULL, true, 'قطعة', 250, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000006000000'::uuid, NULL, 'صيانة', 1, 1, false, NULL, NULL, false, NULL, NULL, 6, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000006010000'::uuid, '0f1c0205-0000-7000-8000-000006000000'::uuid, 'سقف', 2, NULL, false, NULL, NULL, true, 'بند', 4000, 1, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000006020000'::uuid, '0f1c0205-0000-7000-8000-000006000000'::uuid, 'وصلة مياه', 2, NULL, false, NULL, NULL, true, 'بند', 1200, 2, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000006030000'::uuid, '0f1c0205-0000-7000-8000-000006000000'::uuid, 'حمام', 2, NULL, false, NULL, NULL, true, 'بند', 6000, 3, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;
INSERT INTO ben."NeedCategories" ("Id", "ParentId", "NameAr", "Level", "Target", "IsSensitive", "MinAge", "SocialStatusFilter", "IsSelectable", "DefaultUnit", "DefaultUnitCost", "SortOrder", "IsActive", "CreatedAtUtc")
VALUES ('0f1c0205-0000-7000-8000-000006040000'::uuid, '0f1c0205-0000-7000-8000-000006000000'::uuid, 'أرضية', 2, NULL, false, NULL, NULL, true, 'بند', 3000, 4, true, now() AT TIME ZONE 'UTC') ON CONFLICT DO NOTHING;

-- F8/D4: the stored totals of the existing families, from the source rows; MonthlyIncome is not touched (no income
-- lines exist yet, so it keeps its typed value).
UPDATE ben."Families" f SET
  "MembersCount" = c.n,
  "IncomePerCapita" = CASE WHEN c.n > 0 THEN 0 END
FROM (SELECT fa."Id", (SELECT count(*) FROM ben."Beneficiaries" b WHERE b."FamilyId" = fa."Id" AND b."Status" = 1)::int AS n
      FROM ben."Families" fa) c
WHERE c."Id" = f."Id";
""";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "BenefitsFromFoodBank",
            schema: "ben",
            table: "Families",
            type: "boolean",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "CenterId",
            schema: "ben",
            table: "Families",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "GovernorateId",
            schema: "ben",
            table: "Families",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "HasRationCard",
            schema: "ben",
            table: "Families",
            type: "boolean",
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "IncomePerCapita",
            schema: "ben",
            table: "Families",
            type: "numeric(12,2)",
            precision: 12,
            scale: 2,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "MembersCount",
            schema: "ben",
            table: "Families",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<decimal>(
            name: "NetIncome",
            schema: "ben",
            table: "Families",
            type: "numeric(12,2)",
            precision: 12,
            scale: 2,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<int>(
            name: "OpenNeedsCount",
            schema: "ben",
            table: "Families",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<decimal>(
            name: "OpenNeedsMonthlyCost",
            schema: "ben",
            table: "Families",
            type: "numeric(12,2)",
            precision: 12,
            scale: 2,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<decimal>(
            name: "OpenNeedsOneTimeCost",
            schema: "ben",
            table: "Families",
            type: "numeric(12,2)",
            precision: 12,
            scale: 2,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<decimal>(
            name: "TotalExpenses",
            schema: "ben",
            table: "Families",
            type: "numeric(12,2)",
            precision: 12,
            scale: 2,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<decimal>(
            name: "TotalIncome",
            schema: "ben",
            table: "Families",
            type: "numeric(12,2)",
            precision: 12,
            scale: 2,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<int>(
            name: "TotalNeedsCount",
            schema: "ben",
            table: "Families",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<Guid>(
            name: "VillageId",
            schema: "ben",
            table: "Families",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "WaitingLinesCount",
            schema: "ben",
            table: "Families",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateTable(
            name: "DocumentTypes",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "ar_eg_icu"),
                SortOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
            },
            constraints: table => table.PrimaryKey("PK_DocumentTypes", x => x.Id));

        migrationBuilder.CreateTable(
            name: "ExpenseTypes",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "ar_eg_icu"),
                SortOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
            },
            constraints: table => table.PrimaryKey("PK_ExpenseTypes", x => x.Id));

        migrationBuilder.CreateTable(
            name: "FamilyHousing",
            schema: "ben",
            columns: table => new
            {
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                DwellingType = table.Column<short>(type: "smallint", nullable: true),
                Tenure = table.Column<short>(type: "smallint", nullable: true),
                FloorsCount = table.Column<short>(type: "smallint", nullable: true),
                RoomsCount = table.Column<short>(type: "smallint", nullable: true),
                Bathroom = table.Column<short>(type: "smallint", nullable: true),
                Roof = table.Column<short>(type: "smallint", nullable: true),
                Walls = table.Column<short>(type: "smallint", nullable: true),
                Flooring = table.Column<short>(type: "smallint", nullable: true),
                Paint = table.Column<short>(type: "smallint", nullable: true),
                OverallCondition = table.Column<short>(type: "smallint", nullable: true),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FamilyHousing", x => x.FamilyId);
                table.CheckConstraint("CK_FamilyHousing_Enums", "(\"DwellingType\" IS NULL OR \"DwellingType\" BETWEEN 1 AND 3) AND (\"Tenure\" IS NULL OR \"Tenure\" BETWEEN 1 AND 5) AND (\"Bathroom\" IS NULL OR \"Bathroom\" BETWEEN 1 AND 3) AND (\"Roof\" IS NULL OR \"Roof\" BETWEEN 1 AND 4) AND (\"Walls\" IS NULL OR \"Walls\" BETWEEN 1 AND 3) AND (\"Flooring\" IS NULL OR \"Flooring\" BETWEEN 1 AND 4) AND (\"Paint\" IS NULL OR \"Paint\" BETWEEN 1 AND 3) AND (\"OverallCondition\" IS NULL OR \"OverallCondition\" BETWEEN 1 AND 4)");
                table.CheckConstraint("CK_FamilyHousing_Floors", "\"FloorsCount\" BETWEEN 0 AND 50");
                table.CheckConstraint("CK_FamilyHousing_Rooms", "\"RoomsCount\" BETWEEN 0 AND 50");
                table.ForeignKey(
                    name: "FK_FamilyHousing_Families_FamilyId",
                    column: x => x.FamilyId,
                    principalSchema: "ben",
                    principalTable: "Families",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "FamilyResearch",
            schema: "ben",
            columns: table => new
            {
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                ResearcherName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true, collation: "ar_eg_icu"),
                ResearchDate = table.Column<DateOnly>(type: "date", nullable: true),
                ResearcherOpinion = table.Column<short>(type: "smallint", nullable: true),
                AidInKind = table.Column<bool>(type: "boolean", nullable: false),
                AidCash = table.Column<bool>(type: "boolean", nullable: false),
                ResearcherNotes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                ReviewerName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true, collation: "ar_eg_icu"),
                ReviewDate = table.Column<DateOnly>(type: "date", nullable: true),
                ReviewerNotes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FamilyResearch", x => x.FamilyId);
                table.CheckConstraint("CK_FamilyResearch_Opinion", "\"ResearcherOpinion\" IS NULL OR \"ResearcherOpinion\" BETWEEN 1 AND 3");
                table.ForeignKey(
                    name: "FK_FamilyResearch_Families_FamilyId",
                    column: x => x.FamilyId,
                    principalSchema: "ben",
                    principalTable: "Families",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Governorates",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "ar_eg_icu"),
                SortOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
            },
            constraints: table => table.PrimaryKey("PK_Governorates", x => x.Id));

        migrationBuilder.CreateTable(
            name: "IncomeTypes",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "ar_eg_icu"),
                SortOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
            },
            constraints: table => table.PrimaryKey("PK_IncomeTypes", x => x.Id));

        migrationBuilder.CreateTable(
            name: "NeedCategories",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "ar_eg_icu"),
                Level = table.Column<short>(type: "smallint", nullable: false),
                Target = table.Column<short>(type: "smallint", nullable: true),
                IsSensitive = table.Column<bool>(type: "boolean", nullable: false),
                MinAge = table.Column<short>(type: "smallint", nullable: true),
                SocialStatusFilter = table.Column<string>(type: "jsonb", nullable: true),
                IsSelectable = table.Column<bool>(type: "boolean", nullable: false),
                DefaultUnit = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true, collation: "ar_eg_icu"),
                DefaultUnitCost = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NeedCategories", x => x.Id);
                table.CheckConstraint("CK_NeedCategories_Cost", "\"DefaultUnitCost\" IS NULL OR \"DefaultUnitCost\" >= 0");
                table.CheckConstraint("CK_NeedCategories_Level", "\"Level\" BETWEEN 1 AND 3");
                table.CheckConstraint("CK_NeedCategories_MinAge", "\"MinAge\" IS NULL OR \"MinAge\" BETWEEN 0 AND 120");
                table.CheckConstraint("CK_NeedCategories_Parent", "(\"Level\" = 1) = (\"ParentId\" IS NULL)");
                table.CheckConstraint("CK_NeedCategories_RootRules", "(\"Level\" = 1 AND \"Target\" IS NOT NULL) OR (\"Level\" > 1 AND \"Target\" IS NULL AND NOT \"IsSensitive\" AND \"MinAge\" IS NULL AND \"SocialStatusFilter\" IS NULL)");
                table.CheckConstraint("CK_NeedCategories_Target", "\"Target\" IS NULL OR \"Target\" BETWEEN 1 AND 3");
                table.ForeignKey(
                    name: "FK_NeedCategories_NeedCategories_ParentId",
                    column: x => x.ParentId,
                    principalSchema: "ben",
                    principalTable: "NeedCategories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Centers",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                GovernorateId = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "ar_eg_icu"),
                SortOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Centers", x => x.Id);
                table.ForeignKey(
                    name: "FK_Centers_Governorates_GovernorateId",
                    column: x => x.GovernorateId,
                    principalSchema: "ben",
                    principalTable: "Governorates",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Needs",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NeedNumber = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: true),
                CategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)1),
                Priority = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)2),
                RequestedOn = table.Column<DateOnly>(type: "date", nullable: false),
                OneTimeCost = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                MonthlyCost = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                LinesCount = table.Column<int>(type: "integer", nullable: false),
                OpenLinesCount = table.Column<int>(type: "integer", nullable: false),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Needs", x => x.Id);
                table.CheckConstraint("CK_Needs_Priority", "\"Priority\" IN (1, 2)");
                table.CheckConstraint("CK_Needs_Status", "\"Status\" BETWEEN 1 AND 5");
                table.ForeignKey(
                    name: "FK_Needs_Beneficiaries_BeneficiaryId",
                    column: x => x.BeneficiaryId,
                    principalSchema: "ben",
                    principalTable: "Beneficiaries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Needs_Families_FamilyId",
                    column: x => x.FamilyId,
                    principalSchema: "ben",
                    principalTable: "Families",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Needs_NeedCategories_CategoryId",
                    column: x => x.CategoryId,
                    principalSchema: "ben",
                    principalTable: "NeedCategories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Villages",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                CenterId = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, collation: "ar_eg_icu"),
                SortOrder = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Villages", x => x.Id);
                table.ForeignKey(
                    name: "FK_Villages_Centers_CenterId",
                    column: x => x.CenterId,
                    principalSchema: "ben",
                    principalTable: "Centers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "NeedLines",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NeedId = table.Column<Guid>(type: "uuid", nullable: false),
                CategoryId = table.Column<Guid>(type: "uuid", nullable: false),
                Description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true, collation: "ar_eg_icu"),
                Quantity = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                Unit = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true, collation: "ar_eg_icu"),
                UnitCost = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                TotalCost = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                Frequency = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)1),
                StartDate = table.Column<DateOnly>(type: "date", nullable: true),
                NeededBy = table.Column<DateOnly>(type: "date", nullable: true),
                ProviderOrPlace = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true, collation: "ar_eg_icu"),
                Priority = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)2),
                Status = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)1),
                StatusDate = table.Column<DateOnly>(type: "date", nullable: false),
                StatusNote = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NeedLines", x => x.Id);
                table.CheckConstraint("CK_NeedLines_Frequency", "\"Frequency\" BETWEEN 1 AND 3");
                table.CheckConstraint("CK_NeedLines_Priority", "\"Priority\" IN (1, 2)");
                table.CheckConstraint("CK_NeedLines_Quantity", "\"Quantity\" > 0");
                table.CheckConstraint("CK_NeedLines_Status", "\"Status\" BETWEEN 1 AND 5");
                table.CheckConstraint("CK_NeedLines_Total", "\"TotalCost\" = round(\"Quantity\" * \"UnitCost\", 2)");
                table.CheckConstraint("CK_NeedLines_UnitCost", "\"UnitCost\" >= 0");
                table.ForeignKey(
                    name: "FK_NeedLines_NeedCategories_CategoryId",
                    column: x => x.CategoryId,
                    principalSchema: "ben",
                    principalTable: "NeedCategories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_NeedLines_Needs_NeedId",
                    column: x => x.NeedId,
                    principalSchema: "ben",
                    principalTable: "Needs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "FamilyExpenses",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ExpenseTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: true),
                NeedLineId = table.Column<Guid>(type: "uuid", nullable: true),
                Amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FamilyExpenses", x => x.Id);
                table.CheckConstraint("CK_FamilyExpenses_Amount", "\"Amount\" >= 0");
                table.ForeignKey(
                    name: "FK_FamilyExpenses_Beneficiaries_BeneficiaryId",
                    column: x => x.BeneficiaryId,
                    principalSchema: "ben",
                    principalTable: "Beneficiaries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FamilyExpenses_ExpenseTypes_ExpenseTypeId",
                    column: x => x.ExpenseTypeId,
                    principalSchema: "ben",
                    principalTable: "ExpenseTypes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FamilyExpenses_Families_FamilyId",
                    column: x => x.FamilyId,
                    principalSchema: "ben",
                    principalTable: "Families",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_FamilyExpenses_NeedLines_NeedLineId",
                    column: x => x.NeedLineId,
                    principalSchema: "ben",
                    principalTable: "NeedLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FamilyIncomes",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                IncomeTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                FamilyId = table.Column<Guid>(type: "uuid", nullable: false),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: true),
                NeedLineId = table.Column<Guid>(type: "uuid", nullable: true),
                Amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FamilyIncomes", x => x.Id);
                table.CheckConstraint("CK_FamilyIncomes_Amount", "\"Amount\" >= 0");
                table.ForeignKey(
                    name: "FK_FamilyIncomes_Beneficiaries_BeneficiaryId",
                    column: x => x.BeneficiaryId,
                    principalSchema: "ben",
                    principalTable: "Beneficiaries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FamilyIncomes_Families_FamilyId",
                    column: x => x.FamilyId,
                    principalSchema: "ben",
                    principalTable: "Families",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_FamilyIncomes_IncomeTypes_IncomeTypeId",
                    column: x => x.IncomeTypeId,
                    principalSchema: "ben",
                    principalTable: "IncomeTypes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FamilyIncomes_NeedLines_NeedLineId",
                    column: x => x.NeedLineId,
                    principalSchema: "ben",
                    principalTable: "NeedLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "NeedDocuments",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NeedId = table.Column<Guid>(type: "uuid", nullable: false),
                NeedLineId = table.Column<Guid>(type: "uuid", nullable: true),
                AttachmentId = table.Column<Guid>(type: "uuid", nullable: false),
                DocumentTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                DocumentDate = table.Column<DateOnly>(type: "date", nullable: true),
                Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NeedDocuments", x => x.Id);
                table.ForeignKey(
                    name: "FK_NeedDocuments_Attachments_AttachmentId",
                    column: x => x.AttachmentId,
                    principalSchema: "ben",
                    principalTable: "Attachments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_NeedDocuments_DocumentTypes_DocumentTypeId",
                    column: x => x.DocumentTypeId,
                    principalSchema: "ben",
                    principalTable: "DocumentTypes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_NeedDocuments_NeedLines_NeedLineId",
                    column: x => x.NeedLineId,
                    principalSchema: "ben",
                    principalTable: "NeedLines",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_NeedDocuments_Needs_NeedId",
                    column: x => x.NeedId,
                    principalSchema: "ben",
                    principalTable: "Needs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Families_CenterId",
            schema: "ben",
            table: "Families",
            column: "CenterId");

        migrationBuilder.CreateIndex(
            name: "IX_Families_GovernorateId",
            schema: "ben",
            table: "Families",
            column: "GovernorateId");

        migrationBuilder.CreateIndex(
            name: "IX_Families_VillageId",
            schema: "ben",
            table: "Families",
            column: "VillageId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Families_AddressChain",
            schema: "ben",
            table: "Families",
            sql: "(\"CenterId\" IS NULL OR \"GovernorateId\" IS NOT NULL) AND (\"VillageId\" IS NULL OR \"CenterId\" IS NOT NULL)");

        // FC-FIX-1 (M1): nothing limited the declared size before this release - stop with a clear message rather than a
        // bare constraint failure (correct the rows with PUT first; pre-release-2-checks.sql counts them). Edited in
        // place: FamilyCaseDataV1 had not been deployed (release 2 unreleased).
        migrationBuilder.Sql("""
        DO $$
        BEGIN
          IF EXISTS (SELECT 1 FROM ben."Families" WHERE "DeclaredHouseholdSize" IS NOT NULL AND "DeclaredHouseholdSize" NOT BETWEEN 1 AND 50) THEN
            RAISE EXCEPTION 'FamilyCaseDataV1: % families have a declared household size outside 1..50 - correct them before the migration (pre-release-2-checks.sql)',
              (SELECT count(*) FROM ben."Families" WHERE "DeclaredHouseholdSize" IS NOT NULL AND "DeclaredHouseholdSize" NOT BETWEEN 1 AND 50);
          END IF;
        END $$;
        """);

        migrationBuilder.AddCheckConstraint(
            name: "CK_Families_HouseholdSize",
            schema: "ben",
            table: "Families",
            sql: "\"DeclaredHouseholdSize\" IS NULL OR \"DeclaredHouseholdSize\" BETWEEN 1 AND 50");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Families_Totals",
            schema: "ben",
            table: "Families",
            sql: "\"TotalIncome\" >= 0 AND \"TotalExpenses\" >= 0");

        migrationBuilder.CreateIndex(
            name: "UX_Centers_Name",
            schema: "ben",
            table: "Centers",
            columns: new[] { "GovernorateId", "NameAr" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_DocumentTypes_Name",
            schema: "ben",
            table: "DocumentTypes",
            column: "NameAr",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_ExpenseTypes_Name",
            schema: "ben",
            table: "ExpenseTypes",
            column: "NameAr",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FamilyExpenses_BeneficiaryId",
            schema: "ben",
            table: "FamilyExpenses",
            column: "BeneficiaryId");

        migrationBuilder.CreateIndex(
            name: "IX_FamilyExpenses_ExpenseTypeId",
            schema: "ben",
            table: "FamilyExpenses",
            column: "ExpenseTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_FamilyExpenses_NeedLineId",
            schema: "ben",
            table: "FamilyExpenses",
            column: "NeedLineId");

        migrationBuilder.CreateIndex(
            name: "UX_FamilyExpenses_Line",
            schema: "ben",
            table: "FamilyExpenses",
            columns: new[] { "FamilyId", "BeneficiaryId", "ExpenseTypeId", "NeedLineId" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_FamilyIncomes_BeneficiaryId",
            schema: "ben",
            table: "FamilyIncomes",
            column: "BeneficiaryId");

        migrationBuilder.CreateIndex(
            name: "IX_FamilyIncomes_IncomeTypeId",
            schema: "ben",
            table: "FamilyIncomes",
            column: "IncomeTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_FamilyIncomes_NeedLineId",
            schema: "ben",
            table: "FamilyIncomes",
            column: "NeedLineId");

        migrationBuilder.CreateIndex(
            name: "UX_FamilyIncomes_Line",
            schema: "ben",
            table: "FamilyIncomes",
            columns: new[] { "FamilyId", "BeneficiaryId", "IncomeTypeId", "NeedLineId" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_FamilyResearch_Opinion",
            schema: "ben",
            table: "FamilyResearch",
            column: "ResearcherOpinion");

        migrationBuilder.CreateIndex(
            name: "UX_Governorates_Name",
            schema: "ben",
            table: "Governorates",
            column: "NameAr",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_IncomeTypes_Name",
            schema: "ben",
            table: "IncomeTypes",
            column: "NameAr",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_NeedCategories_ParentId",
            schema: "ben",
            table: "NeedCategories",
            column: "ParentId");

        migrationBuilder.CreateIndex(
            name: "UX_NeedCategories_Sibling",
            schema: "ben",
            table: "NeedCategories",
            columns: new[] { "ParentId", "NameAr" },
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_NeedDocuments_AttachmentId",
            schema: "ben",
            table: "NeedDocuments",
            column: "AttachmentId");

        migrationBuilder.CreateIndex(
            name: "IX_NeedDocuments_DocumentTypeId",
            schema: "ben",
            table: "NeedDocuments",
            column: "DocumentTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_NeedDocuments_NeedLineId",
            schema: "ben",
            table: "NeedDocuments",
            column: "NeedLineId");

        migrationBuilder.CreateIndex(
            name: "UX_NeedDocuments_Need_Attachment",
            schema: "ben",
            table: "NeedDocuments",
            columns: new[] { "NeedId", "AttachmentId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_NeedLines_CategoryId",
            schema: "ben",
            table: "NeedLines",
            column: "CategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_NeedLines_NeedId",
            schema: "ben",
            table: "NeedLines",
            column: "NeedId");

        migrationBuilder.CreateIndex(
            name: "IX_NeedLines_Waiting",
            schema: "ben",
            table: "NeedLines",
            column: "StatusDate",
            filter: "\"Status\" = 2");

        migrationBuilder.CreateIndex(
            name: "IX_Needs_BeneficiaryId",
            schema: "ben",
            table: "Needs",
            column: "BeneficiaryId");

        migrationBuilder.CreateIndex(
            name: "IX_Needs_Category_Status",
            schema: "ben",
            table: "Needs",
            columns: new[] { "CategoryId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_Needs_FamilyId",
            schema: "ben",
            table: "Needs",
            column: "FamilyId");

        migrationBuilder.CreateIndex(
            name: "UX_Needs_Number",
            schema: "ben",
            table: "Needs",
            column: "NeedNumber",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_Needs_OneOpenPerRoot",
            schema: "ben",
            table: "Needs",
            columns: new[] { "FamilyId", "BeneficiaryId", "CategoryId" },
            unique: true,
            filter: "\"Status\" IN (1, 2, 3)")
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "UX_Villages_Name",
            schema: "ben",
            table: "Villages",
            columns: new[] { "CenterId", "NameAr" },
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_Families_Centers_CenterId",
            schema: "ben",
            table: "Families",
            column: "CenterId",
            principalSchema: "ben",
            principalTable: "Centers",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_Families_Governorates_GovernorateId",
            schema: "ben",
            table: "Families",
            column: "GovernorateId",
            principalSchema: "ben",
            principalTable: "Governorates",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_Families_Villages_VillageId",
            schema: "ben",
            table: "Families",
            column: "VillageId",
            principalSchema: "ben",
            principalTable: "Villages",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        // FC A2 (F9): the seeds, with fixed ids (0f1c02xx-…) so Up/Down/Up gives the same rows; ON CONFLICT DO NOTHING
        // keeps an existing row (by id or by name) untouched. Governorates carry the national-id governorate code.
        // Default unit costs are placeholders for the owner (they only prefill a need line).
        migrationBuilder.Sql(SeedSql);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP SEQUENCE IF EXISTS ben.need_number_seq;");

        migrationBuilder.DropForeignKey(
            name: "FK_Families_Centers_CenterId",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropForeignKey(
            name: "FK_Families_Governorates_GovernorateId",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropForeignKey(
            name: "FK_Families_Villages_VillageId",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropTable(
            name: "FamilyExpenses",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "FamilyHousing",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "FamilyIncomes",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "FamilyResearch",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "NeedDocuments",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "Villages",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "ExpenseTypes",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "IncomeTypes",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "DocumentTypes",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "NeedLines",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "Centers",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "Needs",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "Governorates",
            schema: "ben");

        migrationBuilder.DropTable(
            name: "NeedCategories",
            schema: "ben");

        migrationBuilder.DropIndex(
            name: "IX_Families_CenterId",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropIndex(
            name: "IX_Families_GovernorateId",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropIndex(
            name: "IX_Families_VillageId",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Families_AddressChain",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Families_HouseholdSize",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Families_Totals",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropColumn(
            name: "BenefitsFromFoodBank",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropColumn(
            name: "CenterId",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropColumn(
            name: "GovernorateId",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropColumn(
            name: "HasRationCard",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropColumn(
            name: "IncomePerCapita",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropColumn(
            name: "MembersCount",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropColumn(
            name: "NetIncome",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropColumn(
            name: "OpenNeedsCount",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropColumn(
            name: "OpenNeedsMonthlyCost",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropColumn(
            name: "OpenNeedsOneTimeCost",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropColumn(
            name: "TotalExpenses",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropColumn(
            name: "TotalIncome",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropColumn(
            name: "TotalNeedsCount",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropColumn(
            name: "VillageId",
            schema: "ben",
            table: "Families");

        migrationBuilder.DropColumn(
            name: "WaitingLinesCount",
            schema: "ben",
            table: "Families");
    }
}
