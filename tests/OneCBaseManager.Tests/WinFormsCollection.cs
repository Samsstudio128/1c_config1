using Xunit;

namespace OneCBaseManager.Tests;

/// <summary>
/// WinForms-контролы требуют STA-потока. xUnit v2 не умеет запускать тест в STA,
/// поэтому тесты раскладки идут отдельной коллекцией, а создание окон выполняется
/// на выделенном STA-потоке (см. <see cref="LayoutTests"/> и StaRunner).
/// </summary>
[CollectionDefinition("winforms", DisableParallelization = true)]
public class WinFormsCollection
{
}
