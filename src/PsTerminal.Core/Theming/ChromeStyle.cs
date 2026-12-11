namespace PsTerminal.Core.Theming;

/// <summary>Продукт абстрактної фабрики №3: кольори «рамки» вікна (вкладки, панель, акцент).</summary>
public sealed record ChromeStyle(
    bool IsDark,
    RgbColor WindowBackground,
    RgbColor TabActive,
    RgbColor TabInactive,
    RgbColor TabHover,
    RgbColor Text,
    RgbColor TextDim,
    RgbColor Accent,
    RgbColor Border);
