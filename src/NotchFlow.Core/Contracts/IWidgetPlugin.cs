using NotchFlow.Core.Enums;

namespace NotchFlow.Core.Contracts;

public interface IWidgetPlugin : IDisposable
{
    string Id { get; }
    string DisplayName { get; }
    WidgetTab Tab { get; }
    int SortOrder { get; }
    object View { get; }
    Task InitializeAsync(IServiceProvider services);
    void OnExpanded();
    void OnCollapsed();
}
