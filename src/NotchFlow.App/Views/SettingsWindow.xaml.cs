using System.Windows;
using System.Windows.Controls;
using NotchFlow.Services.AI;

namespace NotchFlow.App.Views;

public partial class SettingsWindow : Window
{
    private readonly AiAssistantService? _ai;

    public SettingsWindow(AiAssistantService? ai = null)
    {
        InitializeComponent();
        _ai = ai;
        AiProviderCombo.SelectedIndex = 0;
        UpdateAiKeyDisplay();
    }

    private AiProvider GetSelectedAiProvider()
    {
        if (AiProviderCombo.SelectedItem is ComboBoxItem item &&
            Enum.TryParse<AiProvider>(item.Tag?.ToString(), out var p))
        {
            return p;
        }
        return AiProvider.Gemini;
    }

    private void AiProviderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateAiKeyDisplay();
    }

    private void UpdateAiKeyDisplay()
    {
        if (_ai is null || AiKeyStatusText is null) return;
        var provider = GetSelectedAiProvider();
        var isOllama = provider == AiProvider.Ollama;

        AiApiKeyBox.IsEnabled = !isOllama;
        AiApiKeyBox.Password  = string.Empty;
        AiKeyStatusText.Text  = isOllama
            ? "Runs locally on http://localhost:11434 (no API key needed)."
            : (_ai.HasApiKey(provider)
                ? $"An encrypted {provider} key is currently stored. Type below only to replace it."
                : $"No {provider} key stored yet.");
    }

    private void SaveAiKeyIfEntered()
    {
        if (_ai is null) return;
        var provider = GetSelectedAiProvider();
        if (provider != AiProvider.Ollama && !string.IsNullOrWhiteSpace(AiApiKeyBox.Password))
        {
            _ai.SaveApiKey(provider, AiApiKeyBox.Password);
            AiKeyStatusText.Text = $"Encrypted {provider} API key saved.";
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        SaveAiKeyIfEntered();
        StatusLabel.Text = "Settings saved.";
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
