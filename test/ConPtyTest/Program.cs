using System;
using System.Text;
using System.Threading;
using LessRetardedPowershell;

// Diagnostic only: isolates ConPtySession from TerminalControl.
// Starts powershell in a ConPTY, reads output for a few seconds,
// writes a test command, reads again. Prints everything to stdout
// so the road can capture it. ASCII only.
internal static class Program
{
    private static readonly StringBuilder Received = new StringBuilder();
    private static readonly object ReceivedLock = new object();

    private static void Main()
    {
        Console.WriteLine("CONPTY-TEST start");
        var session = new ConPtySession();
        try
        {
            session.Start("powershell.exe -NoLogo -NoExit -Command \"chcp 65001 | Out-Null\"", 80, 24);
        }
        catch (Exception ex)
        {
            Console.WriteLine("START-FAILED: " + ex.GetType().Name + " " + ex.Message);
            return;
        }
        Console.WriteLine("STARTED IsRunning=" + session.IsRunning);

        var reader = new Thread(() =>
        {
            var buffer = new byte[4096];
            try
            {
                while (true)
                {
                    int read = session.OutputStream.Read(buffer, 0, buffer.Length);
                    if (read <= 0)
                    {
                        Console.WriteLine("READER pipe-closed read=" + read);
                        return;
                    }
                    string text = Encoding.UTF8.GetString(buffer, 0, read);
                    lock (ReceivedLock)
                    {
                        Received.Append(text);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("READER exception: " + ex.GetType().Name + " " + ex.Message);
            }
        });
        reader.IsBackground = true;
        reader.Start();

        Thread.Sleep(5000);
        string first;
        lock (ReceivedLock)
        {
            first = Received.ToString();
        }
        Console.WriteLine("AFTER-5S bytes=" + Encoding.UTF8.GetByteCount(first));
        Console.WriteLine("AFTER-5S text=[" + first.Replace("\r", "<CR>").Replace("\n", "<LF>") + "]");

        Console.WriteLine("WRITING echo MARKER123");
        session.WriteText("echo MARKER123\r\n");
        Thread.Sleep(3000);
        string second;
        lock (ReceivedLock)
        {
            second = Received.ToString();
        }
        Console.WriteLine("AFTER-WRITE bytes=" + Encoding.UTF8.GetByteCount(second));
        Console.WriteLine("AFTER-WRITE text=[" + second.Replace("\r", "<CR>").Replace("\n", "<LF>") + "]");
        Console.WriteLine("IsRunning=" + session.IsRunning + " exit=" + session.GetExitCode());
        Console.WriteLine("CONPTY-TEST done");
    }
}
