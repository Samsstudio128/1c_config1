using System.Runtime.ExceptionServices;

namespace OneCBaseManager.Tests;

/// <summary>
/// Запускает код на выделенном STA-потоке: WinForms-контролы нельзя создавать в MTA,
/// а xUnit v2 не умеет запускать тесты в STA. Исключения пробрасываются в вызывающий
/// поток без потери стека, поэтому падение теста остаётся осмысленным.
/// </summary>
public static class Sta
{
    public static bool Supported => OperatingSystem.IsWindows();

    public static void Run(Action action) => Run<object?>(() =>
    {
        action();
        return null;
    });

    public static T Run<T>(Func<T> func, int timeoutMs = 60_000)
    {
        // На не-Windows WinForms-окна не создаются: тест ничего не проверяет,
        // но и не должен падать — такие тесты вызывают Sta.Run только ради структуры.
        if (!Supported)
        {
            return default!;
        }

        T? result = default;
        ExceptionDispatchInfo? failure = null;

        var thread = new Thread(() =>
        {
            try
            {
                result = func();
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();

        if (!thread.Join(timeoutMs))
        {
            throw new TimeoutException("STA-поток не завершился за отведённое время (возможен модальный диалог)");
        }

        failure?.Throw();
        return result!;
    }
}
