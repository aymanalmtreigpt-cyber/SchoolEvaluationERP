using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SchoolEvaluationERP.Models;

namespace SchoolEvaluationERP.Views
{
    /// <summary>
    /// محرك التنقل التلقائي السريع (أفقي / رأسي) وإدخال الدرجات الصحيحة فقط داخل جداول التقييم الشهري.
    /// </summary>
    public static class ScoreGridNavigationHelper
    {
        public static bool IsDigitKey(Key key) =>
            (key >= Key.D0 && key <= Key.D9) ||
            (key >= Key.NumPad0 && key <= Key.NumPad9);

        public static void AttachEditorHandlers(
            DataGrid grid,
            DataGridPreparingCellForEditEventArgs e,
            int firstCriteriaColumnIndex,
            int criteriaCount,
            Func<bool> isHorizontalModeGetter,
            Action? onScoreUpdated = null)
        {
            if (e.EditingElement is not TextBox tb) return;
            if (e.Row.Item is not WeeklyScoreRowViewModel empRow) return;

            int gridColIndex = grid.Columns.IndexOf(e.Column);
            int critIndex = gridColIndex - firstCriteriaColumnIndex;
            if (critIndex < 0 || critIndex >= criteriaCount) return;

            int effectiveMaxAllowed = empRow.IsCountBasedMode ? 365 : empRow.GetMaxScoreAt(critIndex);
            int allowedDigitsCount = Math.Max(1, effectiveMaxAllowed.ToString(CultureInfo.InvariantCulture).Length);
            tb.MaxLength = allowedDigitsCount;

            bool isAdvancing = false;
            bool isInternalTextChange = false;

            void TriggerAdvance()
            {
                if (isAdvancing) return;
                isAdvancing = true;

                grid.Dispatcher.BeginInvoke(new Action(() =>
                {
                    CommitAndMoveNext(grid, empRow, critIndex, firstCriteriaColumnIndex, criteriaCount, isHorizontalModeGetter());
                    onScoreUpdated?.Invoke();
                }), DispatcherPriority.Input);
            }

            tb.PreviewTextInput += (_, textArgs) =>
            {
                if (isAdvancing)
                {
                    textArgs.Handled = true;
                    return;
                }

                string norm = WeeklyScoreRowViewModel.NormalizeAsciiDigits(textArgs.Text);
                if (string.IsNullOrEmpty(norm))
                {
                    textArgs.Handled = true;
                    return;
                }

                foreach (char ch in norm)
                {
                    if (!char.IsDigit(ch))
                    {
                        textArgs.Handled = true;
                        return;
                    }
                }

                // منع تجاوز عدد الخانات المسموح به عند الكتابة السريعة أو المتكررة
                int currentRemainingLen = tb.Text.Length - tb.SelectionLength;
                if (currentRemainingLen + norm.Length > allowedDigitsCount)
                {
                    textArgs.Handled = true;
                }
            };

            DataObject.AddPastingHandler(tb, (_, pasteArgs) =>
            {
                if (isAdvancing)
                {
                    pasteArgs.CancelCommand();
                    return;
                }

                if (pasteArgs.DataObject.GetDataPresent(typeof(string)))
                {
                    string pasted = WeeklyScoreRowViewModel.NormalizeAsciiDigits((string)pasteArgs.DataObject.GetData(typeof(string))).Trim();
                    if (pasted.Length == 0 || pasted.Length > allowedDigitsCount || !int.TryParse(pasted, NumberStyles.None, CultureInfo.InvariantCulture, out int _))
                    {
                        pasteArgs.CancelCommand();
                        return;
                    }
                }
                else
                {
                    pasteArgs.CancelCommand();
                }
            });

            tb.PreviewKeyDown += (_, keyArgs) =>
            {
                // منع التكرار التلقائي للأرقام عند الضغط المطول على الكيبورد نهائياً
                if (keyArgs.IsRepeat && (IsDigitKey(keyArgs.Key) || keyArgs.Key == Key.Enter || keyArgs.Key == Key.Tab))
                {
                    keyArgs.Handled = true;
                    return;
                }

                if (keyArgs.Key == Key.Space)
                {
                    keyArgs.Handled = true;
                    return;
                }

                if (keyArgs.Key == Key.Enter)
                {
                    keyArgs.Handled = true;
                    if (isAdvancing) return;

                    string clean = WeeklyScoreRowViewModel.NormalizeAsciiDigits(tb.Text.Trim());
                    if (string.IsNullOrEmpty(clean))
                    {
                        empRow.SetScoreAt(critIndex, null);
                        isInternalTextChange = true;
                        tb.Text = string.Empty;
                        isInternalTextChange = false;
                        TriggerAdvance();
                        return;
                    }

                    int maxScore = effectiveMaxAllowed;
                    int parsed = 0;
                    if (int.TryParse(clean, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                    {
                        parsed = v;
                    }

                    if (parsed > maxScore)
                    {
                        MessageBox.Show(
                            $"الدرجة المدخلة ({parsed}) تتجاوز الحد الأقصى المسموح لهذا العمود ({maxScore}).",
                            "تنبيه تجاوز درجة العمود",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                        parsed = maxScore;
                        isInternalTextChange = true;
                        tb.Text = maxScore.ToString(CultureInfo.InvariantCulture);
                        tb.SelectAll();
                        isInternalTextChange = false;
                        return;
                    }

                    empRow.SetScoreAt(critIndex, Math.Max(0, parsed));
                    isInternalTextChange = true;
                    tb.Text = empRow.GetScoreAt(critIndex).ToString(CultureInfo.InvariantCulture);
                    isInternalTextChange = false;
                    TriggerAdvance();
                }
            };

            void EvaluateCurrentText()
            {
                if (isAdvancing || isInternalTextChange) return;

                string rawText = tb.Text.Trim();
                if (string.IsNullOrEmpty(rawText))
                {
                    empRow.SetScoreAt(critIndex, null);
                    onScoreUpdated?.Invoke();
                    return;
                }

                string clean = WeeklyScoreRowViewModel.NormalizeAsciiDigits(rawText);
                if (!int.TryParse(clean, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val))
                    return;

                int maxScore = effectiveMaxAllowed;
                int maxDigits = allowedDigitsCount;

                if (val > maxScore)
                {
                    MessageBox.Show(
                        $"الدرجة المدخلة ({val}) للموظف ({empRow.EvaluationName}) تتجاوز الدرجة القصوى لهذا العمود وهي ({maxScore}) درجة.",
                        "تنبيه تجاوز الدرجة القصوى",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);

                    isInternalTextChange = true;
                    empRow.SetScoreAt(critIndex, maxScore);
                    tb.Text = maxScore.ToString(CultureInfo.InvariantCulture);
                    tb.SelectAll();
                    isInternalTextChange = false;
                    onScoreUpdated?.Invoke();
                    return;
                }

                empRow.SetScoreAt(critIndex, val);
                onScoreUpdated?.Invoke();

                bool reachedMaxDigits = clean.Length >= maxDigits;
                bool smartSingleDigitComplete = val > 0 && (val * 10) > maxScore;

                if (reachedMaxDigits || smartSingleDigitComplete)
                {
                    isInternalTextChange = true;
                    tb.Text = val.ToString(CultureInfo.InvariantCulture);
                    isInternalTextChange = false;
                    TriggerAdvance();
                }
            }

            tb.TextChanged += (_, _) => EvaluateCurrentText();

            if (e.EditingEventArgs is TextCompositionEventArgs)
            {
                // بدأ المستخدم الكتابة مباشرة على الخلية قبل فتح التحرير؛ نضع المؤشر في نهاية الرقم المكتوب ونفحص الانتقال الفوري
                tb.Focus();
                tb.CaretIndex = tb.Text.Length;
                EvaluateCurrentText();
            }
            else
            {
                // فتح التحرير بالماوس أو الانتقال التلقائي: نظلل القيمة الحالية ليستبدلها أول رقم يُكتب فوراً
                tb.Focus();
                tb.SelectAll();
            }
        }

        private static void CommitAndMoveNext(
            DataGrid grid,
            WeeklyScoreRowViewModel currentRow,
            int currentCritIndex,
            int firstCriteriaColumnIndex,
            int criteriaCount,
            bool isHorizontal)
        {
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
            grid.CommitEdit(DataGridEditingUnit.Row, true);

            int totalRows = grid.Items.Count;
            if (totalRows == 0 || criteriaCount == 0) return;

            int currentRowIndex = grid.Items.IndexOf(currentRow);
            if (currentRowIndex < 0) return;

            int nextRowIndex = -1;
            int nextCritIndex = -1;

            if (isHorizontal)
            {
                if (currentCritIndex + 1 < criteriaCount)
                {
                    nextRowIndex = currentRowIndex;
                    nextCritIndex = currentCritIndex + 1;
                }
                else if (currentRowIndex + 1 < totalRows)
                {
                    nextRowIndex = currentRowIndex + 1;
                    nextCritIndex = 0;
                }
            }
            else
            {
                if (currentRowIndex + 1 < totalRows)
                {
                    nextRowIndex = currentRowIndex + 1;
                    nextCritIndex = currentCritIndex;
                }
                else if (currentCritIndex + 1 < criteriaCount)
                {
                    nextRowIndex = 0;
                    nextCritIndex = currentCritIndex + 1;
                }
            }

            if (nextRowIndex < 0 || nextCritIndex < 0)
                return;

            int targetGridColIndex = firstCriteriaColumnIndex + nextCritIndex;
            if (targetGridColIndex < 0 || targetGridColIndex >= grid.Columns.Count)
                return;

            object targetItem = grid.Items[nextRowIndex];
            DataGridColumn targetColumn = grid.Columns[targetGridColIndex];

            grid.SelectedItem = targetItem;
            grid.ScrollIntoView(targetItem, targetColumn);
            grid.UpdateLayout();

            var cell = GetCell(grid, nextRowIndex, targetGridColIndex);
            if (cell != null)
            {
                cell.Focus();
            }

            grid.CurrentCell = new DataGridCellInfo(targetItem, targetColumn);
            grid.BeginEdit();
        }

        public static void FocusAndEditCell(DataGrid grid, object targetItem, int targetGridColIndex, bool beginEdit = true)
        {
            if (targetItem == null || targetGridColIndex < 0 || targetGridColIndex >= grid.Columns.Count)
                return;

            int rowIndex = grid.Items.IndexOf(targetItem);
            if (rowIndex < 0) return;

            DataGridColumn targetColumn = grid.Columns[targetGridColIndex];
            grid.SelectedItems.Clear();
            grid.SelectedItem = targetItem;
            grid.ScrollIntoView(targetItem, targetColumn);
            grid.UpdateLayout();

            var cell = GetCell(grid, rowIndex, targetGridColIndex);
            if (cell != null)
            {
                cell.Focus();
            }

            grid.CurrentCell = new DataGridCellInfo(targetItem, targetColumn);
            if (beginEdit)
            {
                grid.BeginEdit();
            }
        }

        private static DataGridCell? GetCell(DataGrid grid, int rowIndex, int columnIndex)
        {
            var rowContainer = grid.ItemContainerGenerator.ContainerFromIndex(rowIndex) as DataGridRow;
            if (rowContainer == null)
            {
                grid.UpdateLayout();
                grid.ScrollIntoView(grid.Items[rowIndex]);
                rowContainer = grid.ItemContainerGenerator.ContainerFromIndex(rowIndex) as DataGridRow;
            }

            if (rowContainer == null) return null;

            var presenter = FindVisualChild<DataGridCellsPresenter>(rowContainer);
            if (presenter == null)
            {
                rowContainer.ApplyTemplate();
                presenter = FindVisualChild<DataGridCellsPresenter>(rowContainer);
            }

            if (presenter == null) return null;

            var cell = presenter.ItemContainerGenerator.ContainerFromIndex(columnIndex) as DataGridCell;
            if (cell == null)
            {
                grid.ScrollIntoView(rowContainer, grid.Columns[columnIndex]);
                cell = presenter.ItemContainerGenerator.ContainerFromIndex(columnIndex) as DataGridCell;
            }

            return cell;
        }

        private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            int childrenCount = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < childrenCount; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T typedChild)
                    return typedChild;

                var found = FindVisualChild<T>(child);
                if (found != null)
                    return found;
            }
            return null;
        }
    }
}



