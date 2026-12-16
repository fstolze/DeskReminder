namespace DeskReminder.Ui;

/// <summary>
/// What the reminder list asks the app to do. The app still shows its WinForms editor, settings and message boxes;
/// <c>owner</c> is the list window's handle, so those dialogs are owned by it.
/// </summary>
public interface IReminderActions
{
    void NewReminder(IntPtr owner);
    void EditReminder(Guid id, IntPtr owner);
    void DeleteReminder(Guid id, IntPtr owner);
    void ToggleEnabled(Guid id, IntPtr owner);
    void ShowSettings(IntPtr owner);
    void ScheduleTestPopup();
    void OpenDataFolder();
    void OpenLogFolder();
}
