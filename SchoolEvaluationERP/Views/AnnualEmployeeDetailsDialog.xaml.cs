using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using SchoolEvaluationERP.Models;
using SchoolEvaluationERP.Services;

namespace SchoolEvaluationERP.Views
{
    public partial class AnnualEmployeeDetailsDialog : Window
    {
        private readonly AnnualEmployeeRowDto _employee;
        private readonly string _periodRangeTitle;
        private readonly AnnualPerformanceReportService _annualService = new();

        public AnnualEmployeeDetailsDialog(AnnualEmployeeRowDto employee, string periodRangeTitle)
        {
            InitializeComponent();
            _employee = employee;
            _periodRangeTitle = periodRangeTitle;

            TxtEmployeeHeaderName.Text = $"👤 سجل الأداء السنوي للموظف: {employee.EvaluationName}";
            TxtEmployeeSubMeta.Text =
                $"الفرع: {employee.BranchName}   |   الفئة: {employee.CategoryName}   |   الوظيفة: {employee.FullJobDisplay}   |   الفترة: ({periodRangeTitle})";

            TxtKpiEmpMonths.Text = employee.EvaluatedMonthsDisplay;
            TxtKpiEmpAverageGrade.Text = $"{employee.AnnualAverageDisplay}  ({employee.GradeText})";
            TxtKpiEmpTrend.Text = employee.TrendDisplay;
            TxtKpiEmpTrend.ToolTip = employee.TrendTooltip;
            TxtKpiEmpTotalIncentive.Text = $"{employee.TotalAnnualIncentive:N0} ريال";

            try
            {
                BorderKpiTrend.Background = (SolidColorBrush)new BrushConverter().ConvertFromString(employee.TrendBgHex)!;
                TxtKpiEmpTrend.Foreground = (SolidColorBrush)new BrushConverter().ConvertFromString(employee.TrendFgHex)!;
            }
            catch { }

            GridEmployeeMonthlyTimeline.ItemsSource = employee.MonthlyTimeline;
            GridEmployeeEvaluatorsSummary.ItemsSource = employee.EvaluatorSummaries;
        }

        private async void BtnExportEmployeeCardPdf_Click(object sender, RoutedEventArgs e)
        {
            string safeName = _employee.EvaluationName.Trim();
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                safeName = safeName.Replace(c, '-');
            }

            var sfd = new SaveFileDialog
            {
                Title = "تصدير بطاقة تقييم الأداء السنوي للموظف (PDF)",
                Filter = "PDF Document (*.pdf)|*.pdf",
                FileName = $"بطاقة_الأداء_السنوي_{safeName}.pdf"
            };

            if (sfd.ShowDialog() != true)
                return;

            BtnExportEmployeeCardPdf.IsEnabled = false;
            try
            {
                string outPath = sfd.FileName;
                await Task.Run(() => _annualService.ExportSingleEmployeeAnnualCardToPdf(_employee, _periodRangeTitle, outPath));

                var openNow = MessageBox.Show(
                    $"✔ تم إصدار بطاقة تقييم الأداء السنوي للموظف ({_employee.EvaluationName}) بحجم A4 بنجاح في المسار:\n{outPath}\n\nهل تريد فتح الملف الآن لمعاينته وطباعته؟",
                    "تم إصدار بطاقة الأداء السنوي",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);

                if (openNow == MessageBoxResult.Yes)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = outPath,
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء توليد ملف الـ PDF:\n{ex.Message}", "خطأ طباعة", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnExportEmployeeCardPdf.IsEnabled = true;
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
