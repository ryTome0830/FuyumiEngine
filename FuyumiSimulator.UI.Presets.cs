using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace FuyumiEngine;

public partial class FuyumiSimulator
{
    void ApplyWeatherPreset(WeatherPreset preset)
    {
        _ambientTempC = preset.AmbientTempC;
        _ambientHumPct = preset.AmbientHumPct;
        _activeWeatherPresetName = preset.Name;
    }

    void OpenPresetNamingDialog()
    {
        _isNamingPreset = true;
        _namingBuffer = string.Empty;
        _isMouseExhaling = false;
        CancelUiInteractions();
#if ANDROID
        RequestMobileTextInput(
            string.Empty,
            false,
            name => PostToGameThread(() =>
            {
                _namingBuffer = name;
                ConfirmSaveCustomPreset();
            }),
            () => PostToGameThread(() => _isNamingPreset = false));
#endif
    }

    void OnWindowTextInput(object sender, TextInputEventArgs e)
    {
        if (_isNamingPreset)
        {
            if (e.Character == '\b')
            {
                if (_namingBuffer.Length > 0)
                {
                    _namingBuffer = _namingBuffer[..^1];
                }
            }
            else if (e.Character == '\r' || e.Character == '\n')
            {
                ConfirmSaveCustomPreset();
            }
            else if (e.Character == '\x1b')
            {
                _isNamingPreset = false;
            }
            else if (!char.IsControl(e.Character) && _namingBuffer.Length < 24)
            {
                _namingBuffer += e.Character;
            }
            return;
        }

        if (_editingSlider == null)
        {
            return;
        }

        char ch = e.Character;
        if (ch == '\b')
        {
            if (_sliderInputReplaceOnFirstChar)
            {
                _sliderInputBuffer = string.Empty;
                _sliderInputReplaceOnFirstChar = false;
                return;
            }
            _sliderInputReplaceOnFirstChar = false;
            if (_sliderInputBuffer.Length > 0)
            {
                _sliderInputBuffer = _sliderInputBuffer[..^1];
            }
        }
        else if (ch == '\r' || ch == '\n')
        {
            CommitSliderInput();
        }
        else if (ch == '\x1b')
        {
            _editingSlider = null;
        }
        else if (ch is >= '0' and <= '9')
        {
            if (_sliderInputReplaceOnFirstChar)
            {
                _sliderInputBuffer = string.Empty;
                _sliderInputReplaceOnFirstChar = false;
            }
            if (_sliderInputBuffer.Length < 10)
            {
                _sliderInputBuffer += ch;
            }
        }
        else if (ch == '.')
        {
            if (_sliderInputReplaceOnFirstChar)
            {
                _sliderInputBuffer = "0";
                _sliderInputReplaceOnFirstChar = false;
            }
            if (!_sliderInputBuffer.Contains('.') && _sliderInputBuffer.Length < 10)
            {
                _sliderInputBuffer = string.IsNullOrEmpty(_sliderInputBuffer) ? "0." : _sliderInputBuffer + ".";
            }
        }
        else if (ch == '-' && _editingSlider.Min < 0f)
        {
            if (_sliderInputReplaceOnFirstChar)
            {
                _sliderInputBuffer = "-";
                _sliderInputReplaceOnFirstChar = false;
            }
            else if (_sliderInputBuffer.Length == 0)
            {
                _sliderInputBuffer = "-";
            }
        }
    }

    void ConfirmSaveCustomPreset()
    {
        string name = _namingBuffer.Trim();
        if (string.IsNullOrEmpty(name))
        {
            name = $"カスタム {_customPresets.Count + 1}";
        }

        CustomPreset preset = new(
            name,
            _ambientTempC,
            _ambientHumPct,
            _breathVelocityMs,
            _mouthDiameterMm);

        _customPresets.Add(preset);
        _activeCustomPresetName = name;
        _activeWeatherPresetName = name;
        _activeBreathPresetName = name;
        _isNamingPreset = false;

        SaveCustomPresetsToDisk();

        // 追加した末尾が見えるよう一番下へスクロール
        _customScrollOffset = float.MaxValue;
    }

    void ApplyCustomPreset(CustomPreset preset)
    {
        _ambientTempC = preset.AmbientTempC;
        _ambientHumPct = preset.AmbientHumPct;
        _breathVelocityMs = preset.BreathVelocityMs;
        _mouthDiameterMm = preset.MouthDiameterMm;

        _activeCustomPresetName = preset.Name;
        _activeWeatherPresetName = preset.Name;
        _activeBreathPresetName = preset.Name;
    }

    void DeleteCustomPreset(int index)
    {
        if (index < 0 || index >= _customPresets.Count)
        {
            return;
        }

        if (_activeCustomPresetName == _customPresets[index].Name)
        {
            _activeCustomPresetName = string.Empty;
        }

        _customPresets.RemoveAt(index);
        SaveCustomPresetsToDisk();
    }

    void SaveCustomPresetsToDisk()
    {
        try
        {
            JsonSerializerOptions options = new() { WriteIndented = true };
            string json = JsonSerializer.Serialize(_customPresets, options);
            File.WriteAllText(CustomPresetFilePath, json);
        }
        catch
        {
            // 書き込み権限がない環境でもアプリ自体は継続動作させる
        }
    }

    void LoadCustomPresetsFromDisk()
    {
        _customPresets.Clear();
        try
        {
            if (!File.Exists(CustomPresetFilePath))
            {
                return;
            }

            string json = File.ReadAllText(CustomPresetFilePath);
            List<CustomPreset> loaded = JsonSerializer.Deserialize<List<CustomPreset>>(json);
            if (loaded != null)
            {
                _customPresets.AddRange(loaded);
            }
        }
        catch
        {
            // 破損時は空リストから開始
        }
    }

    float GetCustomListMaxScroll(int visibleHeight)
    {
        if (_customPresets.Count == 0)
        {
            return 0f;
        }

        float totalHeight = _customPresets.Count * (UiMetrics.CustomItemHeight + UiMetrics.CustomItemGapY) - UiMetrics.CustomItemGapY;
        return MathF.Max(0f, totalHeight - visibleHeight);
    }

    static int GetLeftPanelMaxScroll(in UiLayout layout)
    {
        int contentBottom = UiMetrics.CustomListStartY + layout.CustomListRect.Height;
        int visibleBottom = layout.LeftPanelRect.Bottom - UiMetrics.LeftInnerPadding;
        return Math.Max(0, contentBottom - visibleBottom);
    }

}
