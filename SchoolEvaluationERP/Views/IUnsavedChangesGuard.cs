using System.Threading.Tasks;
using System.Windows;

namespace SchoolEvaluationERP.Views
{
    public interface IUnsavedChangesGuard
    {
        bool HasUnsavedChanges { get; }
        Task<bool> ConfirmSaveOrDiscardBeforeLeaveAsync(string actionLabel = "مغادرة الصفحة");
    }

    public static class UnsavedChangesPromptHelper
    {
        public static MessageBoxResult ShowSaveDiscardCancelPrompt(
            string contextTitle,
            string detailMessage,
            string actionLabel)
        {
            return MessageBox.Show(
                $"⚠ تنبيه: {detailMessage}\n\n" +
                $"هل تود حفظ التعديلات قبل ({actionLabel})؟\n\n" +
                "• اضغط (نعم): لحفظ التعديلات الآن ثم المتابعة.\n" +
                "• اضغط (لا): لتجاهل التعديلات دون حفظ والمتابعة.\n" +
                "• اضغط (إلغاء): للبقاء في الصفحة الحالية.",
                contextTitle,
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning,
                MessageBoxResult.Yes);
        }
    }
}
