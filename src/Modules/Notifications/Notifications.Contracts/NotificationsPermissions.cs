namespace Notifications.Contracts;

public static class NotificationsPermissions
{
    public static class Settings
    {
        /// <summary>«المواعيد للجميع»: the number of days of a kind, for everyone (association_docs#292, "The days"). Held by «مدير النظام» only.</summary>
        public const string Manage = "Notifications.Settings.Manage";
    }
}
