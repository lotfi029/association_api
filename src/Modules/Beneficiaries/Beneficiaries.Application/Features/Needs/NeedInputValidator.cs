using Beneficiaries.Contracts.Needs;
using Beneficiaries.Domain.Needs;
using FluentValidation;

namespace Beneficiaries.Application.Features.Needs;

/// <summary>NWF (04 <c>NeedInput</c>, 03 column sizes): the body's shape, in Arabic. Empty document fields (warehouse,
/// receiver, account, expense category) are allowed - the need is saved «بيانات ناقصة».</summary>
internal sealed class NeedInputValidator : AbstractValidator<NeedInput>
{
    public NeedInputValidator()
    {
        RuleFor(n => n.CategoryId).NotEmpty().WithMessage("اختر بند الاحتياج.");
        RuleFor(n => n.Kind).Must(k => k is NeedInputKinds.Inventory or NeedInputKinds.Finance).WithMessage("اختر نوع الاحتياج: مخزني أو مالي.");
        RuleFor(n => n.ItemId).NotEmpty().When(n => n.Kind == NeedInputKinds.Inventory).WithMessage("اختر الصنف.");
        RuleFor(n => n.Quantity).NotNull().GreaterThan(0).LessThanOrEqualTo(NeedShape.QuantityMax).PrecisionScale(18, 3, true)
            .When(n => n.Kind == NeedInputKinds.Inventory).WithMessage("الكمية رقم موجب بثلاث خانات عشرية على الأكثر.");
        RuleFor(n => n.Amount).NotNull().GreaterThan(0).LessThanOrEqualTo(NeedShape.AmountMax).PrecisionScale(12, 2, true)
            .When(n => n.Kind == NeedInputKinds.Finance && n.Amount is not null).WithMessage("المبلغ رقم موجب بخانتين عشريتين على الأكثر.");
        RuleFor(n => n.ReceiverName).MaximumLength(Need.ReceiverNameMax).WithMessage($"اسم المستلم حتى {Need.ReceiverNameMax} حرف.");
        RuleFor(n => n.ReceiverNationalId).MaximumLength(Need.ReceiverNationalIdMax).WithMessage($"الرقم القومي للمستلم حتى {Need.ReceiverNationalIdMax} حرف.");
        RuleFor(n => n.ReceiverPhone).MaximumLength(Need.ReceiverPhoneMax).WithMessage($"هاتف المستلم حتى {Need.ReceiverPhoneMax} حرف.");
        RuleFor(n => n.Description).MaximumLength(Need.DescriptionMax).WithMessage($"الوصف حتى {Need.DescriptionMax} حرف.");
        RuleFor(n => n.Notes).MaximumLength(Need.NotesMax).WithMessage($"الملاحظات حتى {Need.NotesMax} حرف.");
    }
}

internal sealed class CreateNeedValidator : AbstractValidator<CreateNeedCommand>
{
    public CreateNeedValidator() => RuleFor(c => c.Need).NotNull().WithMessage("بيانات الاحتياج مطلوبة.").SetValidator(new NeedInputValidator());
}

internal sealed class UpdateNeedValidator : AbstractValidator<UpdateNeedCommand>
{
    public UpdateNeedValidator() => RuleFor(c => c.Need).NotNull().WithMessage("بيانات الاحتياج مطلوبة.").SetValidator(new NeedInputValidator());
}

internal sealed class CancelNeedValidator : AbstractValidator<CancelNeedCommand>
{
    public CancelNeedValidator() =>
        RuleFor(c => c.Reason).NotEmpty().WithMessage("اكتب سبب الإلغاء.")
            .MaximumLength(Need.StatusReasonMax).WithMessage($"سبب الإلغاء حتى {Need.StatusReasonMax} حرف.");
}
