using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Xml;

namespace miscm
{
    class Program
    {
        #region Init
        /// <summary>
        /// * NAME              : Popup_killer_tool
        /// * CREATION DATE     : 04/22/2020
        /// * AUTOR             : Christiam Alberth Mendoza Ruiz
        /// * DESCRIPTION       : Utility to close pop-up windows in different processes, taking a config.xml file as a reference
        /// </summary>

        protected class ProcessConfig
        {
            public string Name { get; set; }
            public List<PopupConfig> Popups { get; set; } = new List<PopupConfig>();
        }

        protected class PopupConfig
        {
            public string Title { get; set; }
            public IntPtr PhWnd { get; set; }
            public string Contain { get; set; }
            public string Button { get; set; }
        }

        private static List<ProcessConfig> lstProcesses;
        private static int timeSleep;
        private static readonly string pathLog = Environment.CurrentDirectory;
        private static readonly string logFileName = "logFile.txt";
        private static volatile bool isRunning = true;

        /// <summary>
        /// Initializes the application by loading configuration from config.xml
        /// </summary>
        /// <returns>True if initialization was successful, false otherwise</returns>
        private static bool Initialize()
        {
            try
            {
                string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.xml");

                if (!File.Exists(configPath))
                {
                    Console.WriteLine($"Error: Configuration file not found at {configPath}");
                    return false;
                }

                XmlDocument doc = new XmlDocument();
                doc.Load(configPath);

                lstProcesses = new List<ProcessConfig>();
                timeSleep = 1000; // Default value

                foreach (XmlNode node in doc.DocumentElement)
                {
                    if (node.Name.Equals("timeSleep", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!int.TryParse(node.InnerText, out timeSleep) || timeSleep <= 0)
                        {
                            Console.WriteLine("Warning: Invalid timeSleep value, using default (1000ms)");
                            timeSleep = 1000;
                        }
                    }
                    else if (node.Name.Equals("process", StringComparison.OrdinalIgnoreCase))
                    {
                        string processName = node.Attributes?["name"]?.Value;
                        if (string.IsNullOrEmpty(processName))
                        {
                            Console.WriteLine("Warning: Process node without name attribute, skipping");
                            continue;
                        }

                        var processConfig = new ProcessConfig { Name = processName };

                        foreach (XmlNode child in node.ChildNodes)
                        {
                            string title = child.Attributes?["title"]?.Value;
                            string value = child.Attributes?["value"]?.Value;
                            string button = child.Attributes?["button"]?.Value ?? string.Empty;

                            if (!string.IsNullOrEmpty(title) && !string.IsNullOrEmpty(value))
                            {
                                processConfig.Popups.Add(new PopupConfig
                                {
                                    Title = title,
                                    Contain = value,
                                    Button = button
                                });
                            }
                        }

                        lstProcesses.Add(processConfig);
                    }
                }

                WriteLog($"Application started - Monitoring {lstProcesses.Count} process(es)");
                return true;
            }
            catch (XmlException ex)
            {
                Console.WriteLine($"Error: Invalid XML format in config.xml - {ex.Message}");
                return false;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error during initialization: {ex.Message}");
                return false;
            }
        }
        #endregion

        #region Log
        /// <summary>
        /// Writes a log entry to the log file
        /// </summary>
        /// <param name="message">The message to log</param>
        private static void WriteLog(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            try
            {
                string fullPath = Path.Combine(pathLog, logFileName);
                File.AppendAllText(fullPath, $"{message}{Environment.NewLine}");
            }
            catch (IOException ex)
            {
                Console.WriteLine($"Warning: Could not write to log file - {ex.Message}");
            }
        }
        #endregion

        /// <summary>
        /// Gets the caption/text of a window
        /// </summary>
        private static string GetWindowCaptionText(IntPtr hwnd)
        {
            StringBuilder sb = new StringBuilder(256);
            GetWindowCaption(hwnd, sb, 256);
            return sb.ToString();
        }

        /// <summary>
        /// Gets all window titles for a given process
        /// </summary>
        private static IEnumerable<PopupConfig> GetProcessWindows(Process p)
        {
            List<PopupConfig> titles = new List<PopupConfig>();
            foreach (ProcessThread t in p.Threads)
            {
                EnumThreadWindows(t.Id, (hWnd, lParam) =>
                {
                    StringBuilder text = new StringBuilder(200);
                    GetWindowText(hWnd, text, 200);
                    titles.Add(new PopupConfig { PhWnd = hWnd, Title = text.ToString() });
                    return true;
                }, IntPtr.Zero);
            }
            return titles;
        }

        /// <summary>
        /// Gets all child window handles for a parent window
        /// </summary>
        private static List<IntPtr> GetAllChildrenWindowHandles(IntPtr hParent, int maxCount)
        {
            List<IntPtr> children = new List<IntPtr>();
            int ct = 0;
            IntPtr prevChild = IntPtr.Zero;
            IntPtr currChild = IntPtr.Zero;

            while (ct < maxCount)
            {
                currChild = FindWindowEx(hParent, prevChild, null, null);
                if (currChild == IntPtr.Zero)
                {
                    break;
                }

                children.Add(currChild);
                prevChild = currChild;
                ++ct;
            }
            return children;
        }

        /// <summary>
        /// Main entry point
        /// </summary>
        private static void Main(string[] args)
        {
            Console.CancelKeyPress += (sender, e) =>
            {
                e.Cancel = true;
                isRunning = false;
                Console.WriteLine("Shutdown signal received, stopping...");
            };

            if (!Initialize())
            {
                Console.WriteLine("Failed to initialize. Press any key to exit.");
                Console.ReadKey();
                return;
            }

            Console.WriteLine($"Popup Killer started. Monitoring every {timeSleep}ms. Press Ctrl+C to stop.");

            while (isRunning)
            {
                try
                {
                    foreach (ProcessConfig proc in lstProcesses)
                    {
                        Process[] processlist = Process.GetProcessesByName(proc.Name);

                        foreach (var item in processlist)
                        {
                            try
                            {
                                List<PopupConfig> lsPopups = GetProcessWindows(item).ToList();

                                foreach (PopupConfig popup in proc.Popups)
                                {
                                    foreach (var window in lsPopups.Where(o => o.Title.Contains(popup.Title)))
                                    {
                                        var nodes = GetAllChildrenWindowHandles(window.PhWnd, 254);

                                        foreach (var node in nodes)
                                        {
                                            string caption = GetWindowCaptionText(node);

                                            if (caption.Contains(popup.Contain) ||
                                                (!string.IsNullOrEmpty(popup.Button) && caption.Contains(popup.Button)))
                                            {
                                                SendMessage(window.PhWnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                                                string line = $"HOSTNAME: {Environment.MachineName} | PROCESS: {proc.Name} | POPUP: {popup.Title} | TEXT: {caption.Trim()} | TIMESTAMP: {DateTime.Now} | STATE: Closed";
                                                Console.WriteLine(line);
                                                WriteLog(line);
                                            }
                                        }
                                    }
                                }
                            }
                            catch (InvalidOperationException)
                            {
                                // Process exited while we were enumerating
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error in main loop: {ex.Message}");
                    WriteLog($"Error: {ex.Message}");
                }

                Thread.Sleep(timeSleep);
            }

            WriteLog("Application stopped");
            Console.WriteLine("Application stopped.");
        }

        #region External DLL
        private const uint WM_CLOSE = 0x0010;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

        [DllImport("user32", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumThreadWindows(int threadId, EnumWindowsProc callback, IntPtr lParam);

        [DllImport("user32", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "GetWindowText", CharSet = CharSet.Auto)]
        private static extern IntPtr GetWindowCaption(IntPtr hwnd, StringBuilder lpString, int maxCount);
        #endregion
    }
}
