namespace OneCBaseManager.Tests;

public static class TestEnvironment
{
    /// <summary>Ставит кодировку 1251 для чтения старых файлов на Linux-агенте.</summary>
    public static void Init()
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
    }
}
