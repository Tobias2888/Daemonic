namespace Daemonic.App.ViewModels;

public sealed record NotificationRequest(string Title, string Message, bool IsError);
