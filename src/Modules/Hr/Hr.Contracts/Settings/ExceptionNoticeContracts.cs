using BuildingBlocks.Messaging;

namespace Hr.Contracts.Settings;

/// <summary>How many days before its end a permission exception is said to end soon (<c>Permissions.ExpiringSoonDays</c>): the notice on the
/// employees' page and «قرب انتهاء استثناء صلاحية» follow this one number (association_docs#296).</summary>
public sealed record ExceptionNotice(int Days);

public sealed record GetExceptionNoticeQuery : IQuery<ExceptionNotice>;

public sealed record UpdateExceptionNoticeCommand(int Days) : ICommand;
