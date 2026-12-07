using System;
using System.Globalization;
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using FontSize = FuyumiEngine.Config.FontSize;
namespace FuyumiEngine;

public partial class FuyumiSimulator
{
    void DrawAllUiPanels(in UiLayout layout, in PlumeMetrics metrics)
    {
        DrawLeftControlPanel(in layout);
        DrawTopCenterStatusBanner(layout.TopBannerRect, in metrics);
        DrawRightAnalyticsPanel(in layout);
        DrawCustomPresetList(in layout);

        if (_isNamingPreset)
        {
#if !ANDROID
            DrawPresetNamingModal();
#endif
        }
    }

    void DrawCustomPresetList(in UiLayout layout)
    {
        Rectangle listRect = layout.CustomListRect;
        Rectangle visibleListRect = Rectangle.Intersect(listRect, layout.LeftPanelRect);
        _spriteBatch.Draw(_pixelTexture, visibleListRect, new Color(16, 22, 36, 200));
        DrawRectOutline(visibleListRect, 1f, new Color(75, 105, 145, 100));

        if (_customPresets.Count == 0)
        {
            DrawFittedText(
                "右上の「+」で現在の状態を保存",
                new Vector2(visibleListRect.X + 10f, visibleListRect.Y + (visibleListRect.Height - 16f) * 0.5f),
                visibleListRect.Width - 20f,
                FontSize.Text4,
                new Color(145, 165, 195));
            return;
        }

        // スクロール領域外へのはみ出しを防止するためシザークリッピングへ切替
        _spriteBatch.End();

        Rectangle prevScissor = GraphicsDevice.ScissorRectangle;
        Rectangle logicalViewport = new(
            0,
            0,
            (int)(GraphicsDevice.Viewport.Width / UiScale),
            (int)(GraphicsDevice.Viewport.Height / UiScale));
        Rectangle clippedScissor = Rectangle.Intersect(
            Rectangle.Intersect(listRect, layout.LeftPanelRect),
            logicalViewport);
        GraphicsDevice.ScissorRectangle = ToDeviceRectangle(clippedScissor);

        _spriteBatch.Begin(
            SpriteSortMode.Deferred,
            BlendState.AlphaBlend,
            SamplerState.LinearClamp,
            null,
            _scissorRasterizer,
            transformMatrix: Matrix.CreateScale(UiScale));

        UiPointerState pointer = GetPointerInputState();
        Point cursor = new(pointer.X, pointer.Y);
        bool cursorInList = !_isNamingPreset &&
            (!pointer.IsTouch || pointer.IsLeftDown) &&
            Rectangle.Intersect(listRect, layout.LeftPanelRect).Contains(cursor);

        float maxScroll = GetCustomListMaxScroll(listRect.Height);
        int itemWidth = listRect.Width - (maxScroll > 0f ? UiMetrics.CustomScrollbarWidth + 6 : 4);

        for (int i = 0; i < _customPresets.Count; i++)
        {
            CustomPreset preset = _customPresets[i];
            int itemY = listRect.Y + 2 + i * (UiMetrics.CustomItemHeight + UiMetrics.CustomItemGapY) - (int)_customScrollOffset;
            Rectangle itemRect = new(listRect.X + 2, itemY, itemWidth, UiMetrics.CustomItemHeight);

            if (itemRect.Bottom < listRect.Top || itemRect.Top > listRect.Bottom)
            {
                continue;
            }

            Rectangle deleteRect = new(
                itemRect.Right - UiMetrics.CustomDeleteButtonWidth,
                itemRect.Y,
                UiMetrics.CustomDeleteButtonWidth,
                itemRect.Height);

            bool selected = _activeCustomPresetName == preset.Name;
            bool hovered = cursorInList && itemRect.Contains(cursor);
            bool deleteHovered = cursorInList && deleteRect.Contains(cursor);

            Color fill = selected
                ? new Color(35, 115, 175, 235)
                : hovered
                    ? new Color(38, 52, 76, 230)
                    : new Color(24, 34, 52, 220);

            Color border = selected ? new Color(135, 235, 255, 255) : new Color(90, 120, 160, 120);

            _spriteBatch.Draw(_pixelTexture, itemRect, fill);
            DrawRectOutline(itemRect, selected ? 1.5f : 1f, border);

            // 削除ボタン（×）
            Color delBg = deleteHovered ? new Color(195, 65, 75, 230) : new Color(45, 55, 75, 160);
            _spriteBatch.Draw(_pixelTexture, deleteRect, delBg);
            DrawCenteredText("×", deleteRect, FontSize.Text3, deleteHovered ? Color.White : new Color(190, 200, 215));

            // プリセット名＆条件サマリー
            float textMaxW = itemRect.Width - UiMetrics.CustomDeleteButtonWidth - 12f;
            string summary = $"{preset.AmbientTempC:F1}℃ / {preset.AmbientHumPct:F0}% ・ {preset.BreathVelocityMs:F1}m/s";
            DrawFittedText(preset.Name, new Vector2(itemRect.X + 7f, itemRect.Y + 4f), textMaxW, FontSize.Text3, Color.White);
            DrawFittedText(summary, new Vector2(itemRect.X + 7f, itemRect.Y + 23f), textMaxW, FontSize.Text4, new Color(185, 215, 240));
        }

        // スクロールバー描画
        if (maxScroll > 0f)
        {
            float totalContentH = listRect.Height + maxScroll;
            float thumbRatio = Math.Clamp(listRect.Height / totalContentH, 0.15f, 1f);
            int thumbH = Math.Max(18, (int)(listRect.Height * thumbRatio));
            int trackTravel = listRect.Height - thumbH;
            int thumbY = listRect.Y + (int)((_customScrollOffset / maxScroll) * trackTravel);

            Rectangle thumbRect = new(
                listRect.Right - UiMetrics.CustomScrollbarWidth - 2,
                thumbY,
                UiMetrics.CustomScrollbarWidth,
                thumbH);
            _spriteBatch.Draw(_pixelTexture, thumbRect, new Color(120, 175, 225, 190));
        }

        _spriteBatch.End();
        GraphicsDevice.ScissorRectangle = prevScissor;

        // 通常の SpriteBatch 状態に復帰
        _spriteBatch.Begin(
            SpriteSortMode.Deferred,
            BlendState.AlphaBlend,
            SamplerState.LinearClamp,
            null,
            null,
            transformMatrix: Matrix.CreateScale(UiScale));
    }

    void DrawPresetNamingModal()
    {
        int screenW = (int)(GraphicsDevice.Viewport.Width / UiScale);
        int screenH = (int)(GraphicsDevice.Viewport.Height / UiScale);

        // 背景暗幕
        _spriteBatch.Draw(_pixelTexture, new Rectangle(0, 0, screenW, screenH), new Color(5, 8, 15, 180));

        int boxW = 420;
        int boxH = 176;
        Rectangle box = new((screenW - boxW) / 2, (screenH - boxH) / 2, boxW, boxH);

        _spriteBatch.Draw(_pixelTexture, box, new Color(18, 26, 44, 250));
        DrawRectOutline(box, 2f, new Color(125, 225, 255, 255));

        DrawJapaneseText("現在の状態をプリセット保存", new Vector2(box.X + 18f, box.Y + 14f), FontSize.Text2, Color.White);

        string condInfo = $"条件: {_ambientTempC:F1}℃ / {_ambientHumPct:F0}% ｜ 速度 {_breathVelocityMs:F1}m/s ・ 口径 {_mouthDiameterMm:F0}mm";
        DrawFittedText(condInfo, new Vector2(box.X + 18f, box.Y + 44f), boxW - 36f, FontSize.Text4, new Color(175, 210, 240));

        // テキスト入力欄
        Rectangle inputRect = new(box.X + 18, box.Y + 70, boxW - 36, 36);
        _spriteBatch.Draw(_pixelTexture, inputRect, new Color(10, 15, 26, 255));
        DrawRectOutline(inputRect, 1.5f, new Color(110, 210, 250, 230));

        bool blink = ((int)(DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond / 500) % 2) == 0;
        string displayText = string.IsNullOrEmpty(_namingBuffer)
            ? (blink ? "|" : "例: サハラ砂漠")
            : _namingBuffer + (blink ? "|" : string.Empty);

        Color textColor = string.IsNullOrEmpty(_namingBuffer) ? new Color(120, 140, 170) : Color.White;
        DrawFittedText(displayText, new Vector2(inputRect.X + 10f, inputRect.Y + 8f), inputRect.Width - 20f, FontSize.Text3, textColor);

        // 保存・キャンセルボタン
        UiPointerState pointer = GetPointerInputState();
        Point cursor = new(pointer.X, pointer.Y);

        int btnW = (boxW - 48) / 2;
        _modalCancelRect = new Rectangle(box.X + 18, box.Y + 122, btnW, 36);
        _modalSaveRect = new Rectangle(box.X + 30 + btnW, box.Y + 122, btnW, 36);

        bool cancelHover = _modalCancelRect.Contains(cursor);
        bool saveHover = _modalSaveRect.Contains(cursor);

        _spriteBatch.Draw(_pixelTexture, _modalCancelRect, cancelHover ? new Color(65, 78, 102) : new Color(42, 52, 72));
        DrawRectOutline(_modalCancelRect, 1f, new Color(120, 145, 180));
        DrawCenteredText("キャンセル (Esc)", _modalCancelRect, FontSize.Text4, Color.White);

        _spriteBatch.Draw(_pixelTexture, _modalSaveRect, saveHover ? new Color(45, 155, 215) : new Color(32, 120, 180));
        DrawRectOutline(_modalSaveRect, 1.5f, new Color(140, 235, 255));
        DrawCenteredText("保存 (Enter)", _modalSaveRect, FontSize.Text4, Color.White);
    }

    void DrawLeftControlPanel(in UiLayout layout)
    {
        Rectangle panel = layout.LeftPanelRect;
        _spriteBatch.Draw(_pixelTexture, panel, new Color(11, 16, 28, 228));
        DrawRectOutline(panel, 1.5f, new Color(100, 145, 195, 110));

        _spriteBatch.End();
        Rectangle prevScissor = GraphicsDevice.ScissorRectangle;
        GraphicsDevice.ScissorRectangle = ToDeviceRectangle(Rectangle.Intersect(
            panel,
            new Rectangle(
                0,
                0,
                (int)(GraphicsDevice.Viewport.Width / UiScale),
                (int)(GraphicsDevice.Viewport.Height / UiScale))));
        _spriteBatch.Begin(
            SpriteSortMode.Deferred,
            BlendState.AlphaBlend,
            SamplerState.LinearClamp,
            null,
            _scissorRasterizer,
            transformMatrix: Matrix.CreateScale(UiScale));

        float x = layout.LeftContentX;
        float contentW = layout.LeftContentWidth;
        float scrollY = _leftPanelScrollOffset;

        DrawFittedText("冬味シミュレーター", new Vector2(x, UiMetrics.TitleY - scrollY), contentW, FontSize.Text1, Color.White);
        DrawJapaneseText("■ 呼吸コントロール", new Vector2(x, UiMetrics.BreathSectionHeaderY - scrollY), FontSize.Text2, new Color(185, 205, 230));
        DrawJapaneseText("■ 気象プリセット", new Vector2(x, UiMetrics.WeatherSectionHeaderY - scrollY), FontSize.Text2, new Color(185, 205, 230));
        DrawJapaneseText("■ カスタムプリセット", new Vector2(x, UiMetrics.CustomSectionHeaderY - scrollY), FontSize.Text2, new Color(185, 205, 230));
        
        UiPointerState pointer = GetPointerInputState();
        Point cursor = new(pointer.X, pointer.Y);

        foreach (UiButton btn in _buttons)
        {
            bool selected = btn.IsSelected();
            bool hovered = (!pointer.IsTouch || pointer.IsLeftDown) && btn.Bounds.Contains(cursor);

            Color fill = selected
                ? (btn.IsHoldAction ? new Color(40, 145, 195, 245) : new Color(35, 115, 175, 235))
                : hovered
                    ? new Color(38, 52, 76, 230)
                    : new Color(24, 34, 52, 220);

            Color border = selected ? new Color(135, 235, 255, 255) : new Color(90, 120, 160, 120);

            _spriteBatch.Draw(_pixelTexture, btn.Bounds, fill);
            DrawRectOutline(btn.Bounds, selected ? 2f : 1f, border);

            if (string.IsNullOrEmpty(btn.SubLabel))
            {
                DrawCenteredText(btn.Label, btn.Bounds, 14, Color.White);
            }
            else
            {
                float innerMaxW = btn.Bounds.Width - 14f;
                DrawFittedText(btn.Label, new Vector2(btn.Bounds.X + 7f, btn.Bounds.Y + 4f), innerMaxW, FontSize.Text3, Color.White);
                DrawFittedText(btn.SubLabel, new Vector2(btn.Bounds.X + 7f, btn.Bounds.Y + 22f), innerMaxW, FontSize.Text4, new Color(185, 215, 240));
            }
        }

        foreach (UiSlider slider in _sliders)
        {
            float val = slider.Getter();
            float ratio = Math.Clamp((val - slider.Min) / (slider.Max - slider.Min), 0f, 1f);
            bool isEditing = _editingSlider == slider;
            bool isValHovered = !_isNamingPreset && (!pointer.IsTouch || pointer.IsLeftDown) && slider.ValueHitRect.Contains(cursor);

            DrawJapaneseText(slider.Label, new Vector2(slider.TrackRect.X, slider.TrackRect.Y - 20f), FontSize.Text3, new Color(220, 232, 248));

            Rectangle valBox = slider.ValueHitRect;
            if (isEditing)
            {
                _spriteBatch.Draw(_pixelTexture, valBox, new Color(10, 16, 30, 255));
                bool validInput =
                    float.TryParse(_sliderInputBuffer, NumberStyles.Float, CultureInfo.InvariantCulture, out float editValue) &&
                    float.IsFinite(editValue);
                DrawRectOutline(valBox, 1.5f, validInput ? new Color(130, 235, 255, 255) : new Color(255, 110, 110, 255));

                string editStr = _sliderInputBuffer;
                if (_sliderInputReplaceOnFirstChar && !string.IsNullOrEmpty(_sliderInputBuffer))
                {
                    float selectionWidth = MathF.Min(valBox.Width - 8f, MeasureJapaneseText(_sliderInputBuffer, FontSize.Text4) + 4f);
                    _spriteBatch.Draw(
                        _pixelTexture,
                        new Rectangle((int)(valBox.Right - selectionWidth - 4f), valBox.Y + 2, (int)selectionWidth, valBox.Height - 4),
                        new Color(45, 130, 195, 170));
                }

                float editWidth = MeasureJapaneseText(editStr, FontSize.Text4);
                DrawJapaneseText(editStr, new Vector2(valBox.Right - editWidth - 5f, valBox.Y + 2f), FontSize.Text4, Color.White);
            }
            else
            {
                if (isValHovered)
                {
                    _spriteBatch.Draw(_pixelTexture, valBox, new Color(34, 48, 72, 230));
                    DrawRectOutline(valBox, 1f, new Color(110, 185, 235, 190));
                }
                else
                {
                    _spriteBatch.Draw(_pixelTexture, valBox, new Color(20, 30, 48, 170));
                    DrawRectOutline(valBox, 1f, new Color(75, 105, 145, 90));
                }

                string valText = $"{val.ToString(slider.Format, CultureInfo.InvariantCulture)} {slider.Unit}";
                float valWidth = MeasureJapaneseText(valText, FontSize.Text4);
                DrawJapaneseText(valText, new Vector2(valBox.Right - valWidth - 5f, valBox.Y + 2f), FontSize.Text4, new Color(130, 230, 255));
            }

            _spriteBatch.Draw(_pixelTexture, slider.TrackRect, new Color(36, 48, 70, 255));
            Rectangle fillRect = new(slider.TrackRect.X, slider.TrackRect.Y, (int)(slider.TrackRect.Width * ratio), slider.TrackRect.Height);
            _spriteBatch.Draw(_pixelTexture, fillRect, new Color(95, 205, 250, 255));

            int knobX = slider.TrackRect.X + (int)(slider.TrackRect.Width * ratio) - 6;
            Rectangle knobRect = new(knobX, slider.TrackRect.Y - 4, 12, slider.TrackRect.Height + 8);
            _spriteBatch.Draw(_pixelTexture, knobRect, slider.IsDragging ? Color.White : new Color(210, 245, 255));
        }

        _spriteBatch.End();
        GraphicsDevice.ScissorRectangle = prevScissor;
        _spriteBatch.Begin(
            SpriteSortMode.Deferred,
            BlendState.AlphaBlend,
            SamplerState.LinearClamp,
            null,
            null,
            transformMatrix: Matrix.CreateScale(UiScale));
    }

    void DrawTopCenterStatusBanner(Rectangle banner, in PlumeMetrics metrics)
    {
        _spriteBatch.Draw(_pixelTexture, banner, new Color(11, 16, 28, 220));
        DrawRectOutline(banner, 1.5f, new Color(100, 145, 195, 110));

        (string rankLabel, Color rankColor) = metrics.PeakOpticalDepth switch
        {
            >= FuyumiTauThresholdDense => ("★★★★★ 特濃冬味", new Color(120, 255, 190)),
            >= FuyumiTauThresholdClear => ("★★★☆☆ しっかり冬味", new Color(135, 225, 255)),
            >= FuyumiTauThresholdFaint => ("★☆☆☆☆ ほのかな冬味", new Color(245, 220, 130)),
            _ => ("☆☆☆☆☆ 冬味なし", new Color(175, 185, 200))
        };

        float textX = banner.X + 14f;
        float maxW = banner.Width - 28f;

        DrawFittedText($"判定: {rankLabel}", new Vector2(textX, banner.Y + 10f), maxW, FontSize.Text2, rankColor);
        DrawFittedText(
            $"光学的厚さ τ: {metrics.PeakOpticalDepth:F3} (コントラスト {metrics.PeakContrastPct:F1}%) ｜ Peak LWC: {metrics.PeakLwc:F3} g/m³",
            new Vector2(textX, banner.Y + 36f),
            maxW,
            FontSize.Text3,
            new Color(170, 235, 255));
        DrawFittedText(
            $"呼吸: {_activeBreathPresetName} ({_breathVelocityMs:F1}m/s, {_mouthDiameterMm:F0}mm) ｜ 気象: {_activeWeatherPresetName} ({_ambientTempC:F1}℃, {_ambientHumPct:F0}%)",
            new Vector2(textX, banner.Y + 58f),
            maxW,
            FontSize.Text3,
            new Color(210, 225, 245));
    }

    void DrawRightAnalyticsPanel(in UiLayout layout)
    {
        Rectangle panel = layout.RightPanelRect;
        _spriteBatch.Draw(_pixelTexture, panel, new Color(11, 16, 28, 228));
        DrawRectOutline(panel, 1.5f, new Color(100, 145, 195, 110));

        DrawJapaneseText("物理プロファイル解析", new Vector2(panel.X + UiMetrics.RightInnerPadding, panel.Y + 10f), FontSize.Text2, Color.White);

        DrawLwcComparisonGraph(layout.LwcGraphRect);
        DrawSaturationCurveGraph(layout.PsychroGraphRect);
    }

    void DrawFittedText(string text, Vector2 position, float maxWidth, int baseFontSize, Color color)
    {
        SpriteFontBase font = _fontSystem.GetFont(baseFontSize);
        float width = font.MeasureString(text).X;

        if (width <= maxWidth || width <= 1f)
        {
            font.DrawText(_spriteBatch, text, position, color);
            return;
        }

        float scale = maxWidth / width;
        font.DrawText(_spriteBatch, text, position, color, scale: new Vector2(scale, scale));
    }

    void DrawJapaneseText(string text, Vector2 position, int fontSize, Color color)
    {
        SpriteFontBase font = _fontSystem.GetFont(fontSize);
        font.DrawText(_spriteBatch, text, position, color);
    }

    float MeasureJapaneseText(string text, int fontSize)
    {
        SpriteFontBase font = _fontSystem.GetFont(fontSize);
        return font.MeasureString(text).X;
    }

    void DrawCenteredText(string text, Rectangle bounds, int fontSize, Color color)
    {
        SpriteFontBase font = _fontSystem.GetFont(fontSize);
        Vector2 size = font.MeasureString(text);
        Vector2 pos = new(bounds.X + (bounds.Width - size.X) * 0.5f, bounds.Y + (bounds.Height - size.Y) * 0.5f);
        font.DrawText(_spriteBatch, text, pos, color);
    }

    void DrawRectOutline(Rectangle rect, float thickness, Color color)
    {
        DrawLine(new Vector2(rect.Left, rect.Top), new Vector2(rect.Right, rect.Top), thickness, color);
        DrawLine(new Vector2(rect.Right, rect.Top), new Vector2(rect.Right, rect.Bottom), thickness, color);
        DrawLine(new Vector2(rect.Right, rect.Bottom), new Vector2(rect.Left, rect.Bottom), thickness, color);
        DrawLine(new Vector2(rect.Left, rect.Bottom), new Vector2(rect.Left, rect.Top), thickness, color);
    }

    static Rectangle ToDeviceRectangle(Rectangle rectangle)
    {
        float scale = MathF.Max(0.01f, UiScale);
        int left = (int)MathF.Floor(rectangle.Left * scale);
        int top = (int)MathF.Floor(rectangle.Top * scale);
        int right = (int)MathF.Ceiling(rectangle.Right * scale);
        int bottom = (int)MathF.Ceiling(rectangle.Bottom * scale);
        return new Rectangle(left, top, right - left, bottom - top);
    }

    void DrawLine(Vector2 start, Vector2 end, float thickness, Color color)
    {
        Vector2 diff = end - start;
        float length = diff.Length();
        if (length < 0.001f)
        {
            return;
        }

        float angle = MathF.Atan2(diff.Y, diff.X);
        _spriteBatch.Draw(
            _pixelTexture,
            start,
            null,
            color,
            angle,
            new Vector2(0f, 0.5f),
            new Vector2(length, thickness),
            SpriteEffects.None,
            0f);
    }
}
