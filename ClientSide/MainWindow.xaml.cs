using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using Newtonsoft.Json;
using ClientSide.Models;
using System.Collections.Generic;

namespace ClientSide
{
    public partial class MainWindow : Window
    {
        // Глобальные переменные для сетевого подключения
        private TcpClient клиент;
        private NetworkStream поток;
        private string имя;
        private string выбранныйПолучатель = ""; // Пустая строка означает отправку всем (Broadcast)

        public MainWindow()
        {
            InitializeComponent();
            // Обработчик закрытия окна для корректного отключения сокета
            Closed += (s, e) => Отключиться();
        }

        // Обработчик клика по кнопке подключения к серверу
        private async void Подключиться_Click(object sender, RoutedEventArgs e)
        {
            // Проверка на пустое имя пользователя
            if (string.IsNullOrWhiteSpace(ИмяПользователя.Text))
            {
                MessageBox.Show("Введите имя пользователя");
                return;
            }

            имя = ИмяПользователя.Text.Trim();
            try
            {
                // Инициализация TCP-клиента и асинхронное подключение к локальному серверу
                клиент = new TcpClient();
                await клиент.ConnectAsync("127.0.0.1", 5000);
                поток = клиент.GetStream(); // Получение потока данных для ввода-вывода

                // Изменение состояния интерфейса при успешном коннекте
                Статус.Text = "Онлайн";
                Статус.Foreground = System.Windows.Media.Brushes.Green;
                КнопкаПодключить.IsEnabled = false;

                // Формирование служебного пакета авторизации (Handshake)
                var регистрация = new ChatMessage
                {
                    Type = "Register", // Специальный тип для регистрации сессии
                    Sender = имя,
                    Content = "Вошел в чат"
                };

                // Сериализация в JSON и отправка байтового массива в сетевой поток
                string jsonReg = JsonConvert.SerializeObject(регистрация);
                byte[] данныеReg = Encoding.UTF8.GetBytes(jsonReg);
                await поток.WriteAsync(данныеReg, 0, данныеReg.Length);
                await поток.FlushAsync(); // Очистка буфера потока

                // Запуск фоновой асинхронной задачи для прослушивания сервера
                _ = ПриниматьСообщения();
                ДобавитьСообщение("--- Подключено к серверу ---");
            }
            catch
            {
                MessageBox.Show("Сервер не запущен!");
            }
        }

        // Бесконечный цикл асинхронного чтения данных от сервера
        private async Task ПриниматьСообщения()
        {
            try
            {
                while (true)
                {
                    byte[] буфер = new byte[1024 * 1024 * 5]; // Буфер приема на 5 Мегабайт
                    int прочитано = await поток.ReadAsync(буфер, 0, буфер.Length);

                    // Если сервер закрыл соединение, ReadAsync вернет 0
                    if (прочитано == 0) break;

                    // Десериализация полученного JSON-пакета обратно в объект ChatMessage
                    string json = Encoding.UTF8.GetString(буфер, 0, прочитано);
                    var сообщение = JsonConvert.DeserializeObject<ChatMessage>(json);

                    if (сообщение != null)
                    {
                        // Перенаправление обработки в UI-поток WPF через Dispatcher
                        await Dispatcher.InvokeAsync(() => ОбработатьСообщение(сообщение));
                    }
                }
            }
            catch { }
            finally
            {
                // Вызов отключения при падении сети или выходе из цикла
                Dispatcher.Invoke(Отключиться);
            }
        }

        // Парсинг типов сообщений и логика отображения в интерфейсе
        private void ОбработатьСообщение(ChatMessage msg)
        {
            switch (msg.Type)
            {
                // Обработка обычного текста
                case "Text":
                    if (string.IsNullOrEmpty(msg.To))
                        ДобавитьСообщение($"{msg.Sender}: {msg.Content}"); // Сообщение в общий чат
                    else
                        ДобавитьСообщение($"[Лично] {msg.Sender}: {msg.Content}"); // Личное сообщение
                    break;

                // Обработка входящего файла
                case "File":
                    var диалог = new SaveFileDialog { FileName = msg.FileName ?? "файл" };
                    if (диалог.ShowDialog() == true)
                    {
                        // Запись бинарного массива байт на жесткий диск
                        File.WriteAllBytes(диалог.FileName, msg.Data);
                        ДобавитьСообщение($"[Файл] {msg.Sender} отправил: {msg.FileName}");
                    }
                    break;

                // Обновление списка активных пользователей
                case "UserList":
                    // Разделение строки имен по запятой в список List
                    var пользователи = msg.Content?.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList() ?? new List<string>();
                    пользователи.Remove(имя); // Удаление собственного имени, чтобы не писать самому себе
                    СписокПользователей.ItemsSource = пользователи; // Привязка данных к ListBox
                    break;
            }
        }

        // Событие выбора пользователя в списке ListBox
        private void ВыборПользователяИзменился(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            // Фиксация имени выделенного пользователя
            выбранныйПолучатель = СписокПользователей.SelectedItem?.ToString() ?? "";
            // Обновление текстового индикатора перед полем ввода
            МеткаПолучателя.Text = string.IsNullOrEmpty(выбранныйПолучатель) ? "Всем:" : $"[{выбранныйПолучатель}]:";
        }

        // Событие клика по кнопке [X] для сброса приватного режима
        private void СброситьПолучателя_Click(object sender, RoutedEventArgs e)
        {
            СписокПользователей.SelectedIndex = -1; // Обнуление индекса выделения в ListBox
            выбранныйПолучатель = "";
            МеткаПолучателя.Text = "Всем:";
        }

        // Отправка текстового сообщения по клику кнопки
        private async void Отправить_Click(object sender, RoutedEventArgs e)
        {
            if (клиент == null || !клиент.Connected || string.IsNullOrEmpty(ПолеСообщения.Text)) return;

            // Инициализация пакета данных
            var сообщение = new ChatMessage
            {
                Type = "Text",
                Sender = имя,
                To = выбранныйПолучатель, // Передача адресата (пусто или конкретное имя)
                Content = ПолеСообщения.Text
            };

            await ОтправитьНаСервер(сообщение);

            // Локальное отображение отправленного текста в окне чата
            string кому = string.IsNullOrEmpty(выбранныйПолучатель) ? "всем" : выбранныйПолучатель;
            ДобавитьСообщение($"[Вы -> {кому}]: {ПолеСообщения.Text}");
            ПолеСообщения.Clear(); // Очистка поля ввода
        }

        // Логика чтения и отправки файла на сервер
        private async void Файл_Click(object sender, RoutedEventArgs e)
        {
            if (клиент == null || !клиент.Connected) return;
            var диалог = new OpenFileDialog();
            if (диалог.ShowDialog() == true)
            {
                // Активация индикатора загрузки на UI
                ПрогрессФайла.Visibility = Visibility.Visible;
                ПрогрессФайла.IsIndeterminate = true;

                // Асинхронное чтение файла целиком в массив байт
                byte[] данные = await File.ReadAllBytesAsync(диалог.FileName);

                // Упаковка метаданных и бинарника в объект сообщения
                var сообщение = new ChatMessage
                {
                    Type = "File",
                    Sender = имя,
                    To = выбранныйПолучатель,
                    FileName = Path.GetFileName(диалог.FileName),
                    Data = данные
                };
                await ОтправитьНаСервер(сообщение);

                // Отключение индикатора прогресса
                ПрогрессФайла.Visibility = Visibility.Collapsed;
                string кому = string.IsNullOrEmpty(выбранныйПолучатель) ? "всем" : выбранныйПолучатель;
                ДобавитьСообщение($"[Вы -> {кому}] отправили файл: {сообщение.FileName}");
            }
        }

        // Общая функция отправки сериализованного JSON-пакета в сокет
        private async Task ОтправитьНаСервер(ChatMessage msg)
        {
            try
            {
                string json = JsonConvert.SerializeObject(msg);
                byte[] данные = Encoding.UTF8.GetBytes(json);
                await поток.WriteAsync(данные, 0, данные.Length);
                await поток.FlushAsync();
            }
            catch
            {
                MessageBox.Show("Соединение потеряно!");
                Отключиться();
            }
        }

        // Добавление строки в ListBox чата и автоматический скролл вниз
        private void ДобавитьСообщение(string текст)
        {
            Чат.Items.Add($"[{DateTime.Now:HH:mm:ss}] {текст}");
            Чат.ScrollIntoView(Чат.Items[^1]); // Скролл к последнему элементу списка
        }

        // Метод закрытия сокетов и сброса состояния интерфейса
        private void Отключиться()
        {
            if (клиент != null)
            {
                клиент.Close();
                клиент = null;
            }
            Статус.Text = "Оффлайн";
            Статус.Foreground = System.Windows.Media.Brushes.Red;
            КнопкаПодключить.IsEnabled = true;
        }
    }
}