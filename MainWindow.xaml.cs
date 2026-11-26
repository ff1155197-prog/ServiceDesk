using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace ServiceDeskWpf
{
    
    internal record ReadResult(List<Ticket> Tickets, List<string> Warnings);

    public partial class MainWindow : Window
    {
        private List<Ticket> tickets = new List<Ticket>();
        public DateTime CheckDate { get; set; } = new DateTime(2026, 10, 1);
        public bool IsHeaderExchangeMode { get; set; } = true;

        public MainWindow()
        {
            InitializeComponent();
            DataContext = this;
        }

       
        public MainWindow(string? path, DateTime checkDate) : this()
        {
            CheckDate = checkDate;
            
            if (ControlDate is DatePicker dp) dp.SelectedDate = checkDate;

            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    var result = CsvStore.Read(path, IsHeaderExchangeMode);
                    tickets = result.Tickets;
                    TicketsGrid.ItemsSource = tickets.ToList();
                    StatusText.Text = $"Загружено: {tickets.Count}; пропущено: {result.Warnings.Count}";
                }
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Ошибка при старте"); }
        }

        private DateTime GetCheckDate()
        {
            if (ControlDate is DatePicker dp && dp.SelectedDate.HasValue)
                return dp.SelectedDate.Value;
            return CheckDate;
        }

        private void LoadTestData_Click(object sender, RoutedEventArgs e)
        {
            tickets = TestData.Create(GetCheckDate());
            TicketsGrid.ItemsSource = tickets.ToList();
            StatusText.Text = $"Встроенных записей: {tickets.Count}";
        }

        private void OpenCsv_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "CSV Files (*.csv)|*.csv" };
            if (dialog.ShowDialog() == true)
            {
                try
                {
                    var result = CsvStore.Read(dialog.FileName, IsHeaderExchangeMode);
                    tickets = result.Tickets;
                    TicketsGrid.ItemsSource = tickets.ToList();
                    StatusText.Text = $"Загружено: {tickets.Count}; пропущено: {result.Warnings.Count}";
                    if (result.Warnings.Count > 0)
                        MessageBox.Show(string.Join(Environment.NewLine, result.Warnings), "Предупреждения импорта");
                }
                catch (Exception ex) { MessageBox.Show(ex.Message, "Ошибка импорта"); }
            }
        }

        private void SaveCsv_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "CSV Files (*.csv)|*.csv" };
            if (dialog.ShowDialog() == true)
            {
                try
                {
                    CsvStore.Write(dialog.FileName, tickets);
                    MessageBox.Show("Файл успешно сохранен", "Экспорт");
                }
                catch (Exception ex) { MessageBox.Show(ex.Message, "Ошибка экспорта"); }
            }
        }

        private void CountOverdue_Click(object sender, RoutedEventArgs e)
        {
            
            int count = CsvStore.CountOverdue(tickets, GetCheckDate());
            MessageBox.Show($"Просроченных незавершенных заявок: {count}", "Контроль");
        }

        private void SelectForOperator_Click(object sender, RoutedEventArgs e)
        {
            
            var selected = OperatorView.Select(tickets, GetCheckDate());
            TicketsGrid.ItemsSource = selected;
            StatusText.Text = $"Для оператора: {selected.Count}; всего: {tickets.Count}";
        }

        private void ShowAll_Click(object sender, RoutedEventArgs e)
        {
            TicketsGrid.ItemsSource = tickets.ToList();
            StatusText.Text = $"Все записи: {tickets.Count}";
        }

        private void ControlDate_Changed(object sender, SelectionChangedEventArgs e)
        {
        }
    }

    internal record Ticket(int Id, string Item, string Owner, DateTime Due, string Status);

    internal static class CsvStore
    {
        private const string CanonicalHeader = "Id;Item;Owner;Due;Status";

        public static ReadResult Read(string path, bool useHeaderExchange)
        {
            var tickets = new List<Ticket>();
            var warnings = new List<string>();
            var lines = File.ReadAllLines(path, Encoding.UTF8);

            if (lines.Length == 0) throw new InvalidDataException("Файл пуст");

            string firstLine = lines[0].TrimStart('\uFEFF');
            var headerCells = firstLine.Split(';');

            int idIdx = 0, itemIdx = 1, ownerIdx = 2, dueIdx = 3, statusIdx = 4;

            if (useHeaderExchange)
            {
                var expectedHeaders = new HashSet<string> { "Id", "Item", "Owner", "Due", "Status" };
                var actualHeaders = headerCells.Select(h => h.Trim()).ToList();

                if (actualHeaders.Count != 5 || !expectedHeaders.SetEquals(actualHeaders))
                    throw new InvalidDataException($"Ожидается заголовок {CanonicalHeader}");

                idIdx = actualHeaders.IndexOf("Id");
                itemIdx = actualHeaders.IndexOf("Item");
                ownerIdx = actualHeaders.IndexOf("Owner");
                dueIdx = actualHeaders.IndexOf("Due");
                statusIdx = actualHeaders.IndexOf("Status");
            }
            else
            {
                if (firstLine != CanonicalHeader)
                    throw new InvalidDataException($"Ожидается заголовок {CanonicalHeader}");
            }

            for (int index = 1; index < lines.Length; index++)
            {
                if (string.IsNullOrWhiteSpace(lines[index])) continue;
                var cells = lines[index].Split(';');
                string? reason = null;

                if (cells.Length != 5) reason = "ожидается пять полей";
                else if (!int.TryParse(cells[idIdx], out _)) reason = "неверный Id";
                else if (string.IsNullOrWhiteSpace(cells[itemIdx]) || string.IsNullOrWhiteSpace(cells[ownerIdx])) reason = "пустое обязательное поле";
                else if (!DateTime.TryParseExact(cells[dueIdx], "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) reason = "неверная дата";
                else if (cells[statusIdx] != "Открыта" && cells[statusIdx] != "Завершена") reason = "неверный статус";

                if (reason != null)
                {
                    warnings.Add($"Строка {index + 1}: {reason}");
                    continue;
                }

                tickets.Add(new Ticket(
                    int.Parse(cells[idIdx], CultureInfo.InvariantCulture), cells[itemIdx], cells[ownerIdx],
                    DateTime.ParseExact(cells[dueIdx], "dd.MM.yyyy", CultureInfo.InvariantCulture), cells[statusIdx]
                ));
            }
            return new ReadResult(tickets, warnings);
        }

        public static void Write(string path, IEnumerable<Ticket> tickets)
        {
            var lines = new List<string> { CanonicalHeader };
            foreach (var t in tickets)
            {
                if (new[] { t.Item, t.Owner, t.Status }.Any(value => value.Contains(';') || value.Contains('\n') || value.Contains('\r')))
                    throw new InvalidDataException("В поле нельзя использовать разделитель или перевод строки");

                lines.Add($"{t.Id};{t.Item};{t.Owner};{t.Due.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)};{t.Status}");
            }
            File.WriteAllLines(path, lines, Encoding.UTF8);
        }

        
        public static int CountOverdue(IEnumerable<Ticket> tickets, DateTime today)
            => tickets.Count(t => t.Status != "Завершена" && t.Due.Date < today.Date);
    }

    internal static class OperatorView
    {
   
        public static List<Ticket> Select(IEnumerable<Ticket> rows, DateTime today)
        {
            return rows.Where(t => t.Status == "Открыта"
                                && t.Due.Date >= today.Date
                                && t.Due.Date <= today.Date.AddDays(2))
                       .OrderBy(t => t.Due)
                       .ThenBy(t => t.Id)
                       .ToList();
        }
    }

    internal static class TestData
    {
        public static List<Ticket> Create(DateTime today)
        {
            return new List<Ticket>
            {
                new Ticket(301, "Микроскоп цифровой", "Ответственный А", today.AddDays(-2), "Открыта"),
                new Ticket(302, "Спектрометр", "Ответственный Б", today.AddDays(-1), "Завершена")
            };
        }
    }
}
