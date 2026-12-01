// 入口。参数用于自动化验收（我截图时用）：
//   --skin star      指定形象
//   --debug          直接打开调试面板
//   --exit-after 20  20 秒后自动退出，避免留孤儿进程

using System;
using System.Threading;
using System.Windows;

namespace DesktopPet
{
    public static class Program
    {
        // 单实例：桌宠只能有一只，否则两只叠在一起，掉落和置顶都会互相打架
        static Mutex _mutex;

        [STAThread]
        public static void Main(string[] args)
        {
            bool isFirst = false;
            try
            {
                _mutex = new Mutex(true, "DesktopPet.SingleInstance.v1", out isFirst);
            }
            catch
            {
                isFirst = true;   // 拿不到互斥体就照常跑，别因为保护机制反而启动不了
            }
            // --multi：跳过单实例锁（测试用，允许同时跑两份做对比）
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].ToLowerInvariant() == "--multi") { isFirst = true; break; }
            }
            if (!isFirst) return;

            int skin = -1;   // -1 表示"没指定"，此时才用上次保存的形象
            bool debug = false;
            bool selfTest = false;
            bool passthrough = true;
            bool eyesClosed = false;
            string pose = null;
            double exitAfter = 0;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                if (a == "--skin" && i + 1 < args.Length)
                {
                    string v = args[i + 1].ToLowerInvariant();
                    if (v == "tall" || v == "normal") skin = 1;
                    else if (v == "winter" || v == "w") skin = 2;
                    else if (v == "deepseek" || v == "ds" || v == "whale") skin = 3;
                    else if (v == "lappland" || v == "lp" || v == "wolf") skin = 4;
                    else skin = 0;
                    i++;
                }
                else if (a == "--debug")
                {
                    debug = true;
                }
                else if (a == "--self-test")
                {
                    selfTest = true;
                }
                else if (a == "--pose" && i + 1 < args.Length)
                {
                    pose = args[i + 1];
                    i++;
                }
                else if (a == "--eyes-closed")
                {
                    eyesClosed = true;
                }
                else if (a == "--no-passthrough")
                {
                    passthrough = false;
                }
                else if (a == "--exit-after" && i + 1 < args.Length)
                {
                    double.TryParse(args[i + 1], out exitAfter);
                    i++;
                }
            }

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;

            // 崩溃要留下证据，否则只能靠猜
            app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs ee)
            {
                Crash(ee.Exception);
                ee.Handled = false;
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs ee)
            {
                Crash(ee.ExceptionObject as Exception);
            };

            try
            {
                PetWindow w = new PetWindow(skin, debug, exitAfter, selfTest, passthrough, eyesClosed, pose);
                app.Run(w);
            }
            catch (Exception ex)
            {
                Crash(ex);
                throw;
            }
        }

        static void Crash(Exception ex)
        {
            try
            {
                string p = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "crash.log");
                string text = DateTime.Now.ToString() + "\r\n"
                    + (ex == null ? "(null)" : ex.ToString()) + "\r\n\r\n";
                System.IO.File.AppendAllText(p, text);
            }
            catch { }
        }
    }
}
