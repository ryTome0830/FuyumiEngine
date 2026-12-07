using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
namespace FuyumiEngine;

public partial class FuyumiSimulator
{
    void UpdateUiControls(UiPointerState pointer, in UiLayout layout)
    {
        bool leftPressed = pointer.IsLeftDown && !_prevPointerState.IsLeftDown;
        bool leftReleased = !pointer.IsLeftDown && _prevPointerState.IsLeftDown;
        bool leftDown = pointer.IsLeftDown;
        Point cursor = new(pointer.X, pointer.Y);

        // 名前入力ダイアログ表示中はダイアログ操作のみ受け付ける
        if (_isNamingPreset)
        {
            _isMouseExhaling = false;
            if (!pointer.IsTouch && leftPressed)
            {
                if (_modalSaveRect.Contains(cursor))
                {
                    ConfirmSaveCustomPreset();
                }
                else if (_modalCancelRect.Contains(cursor))
                {
                    _isNamingPreset = false;
                }
            }
            return;
        }

        Rectangle listRect = layout.CustomListRect;
        Rectangle visibleListRect = Rectangle.Intersect(listRect, layout.LeftPanelRect);
        float maxScroll = GetCustomListMaxScroll(listRect.Height);
        _customScrollOffset = Math.Clamp(_customScrollOffset, 0f, maxScroll);
        int maxPanelScroll = GetLeftPanelMaxScroll(in layout);
        _leftPanelScrollOffset = Math.Clamp(_leftPanelScrollOffset, 0f, maxPanelScroll);

        if (pointer.IsTouch && leftPressed)
        {
            _ignoreNextTouchClick = false;
            _leftPanelTouchCandidate = false;
            _customListTouchCandidate = false;
            _isScrollingLeftPanel = false;
            _isScrollingCustomList = false;

            if (visibleListRect.Contains(cursor))
            {
                _customListTouchCandidate = true;
                _customListTouchStartY = pointer.Y;
                _customListScrollStartOffset = _customScrollOffset;
            }
            else if (layout.LeftPanelRect.Contains(cursor))
            {
                bool onSlider = false;
                foreach (UiSlider slider in _sliders)
                {
                    Rectangle hitArea = new(
                        slider.TrackRect.X - 8,
                        slider.TrackRect.Y - 6,
                        slider.TrackRect.Width + 16,
                        slider.TrackRect.Height + 16);
                    if (slider.ValueHitRect.Contains(cursor) || hitArea.Contains(cursor))
                    {
                        onSlider = true;
                        break;
                    }
                }

                if (!onSlider)
                {
                    _leftPanelTouchCandidate = true;
                    _leftPanelTouchStartY = pointer.Y;
                    _leftPanelScrollStartOffset = _leftPanelScrollOffset;
                }
            }
        }

        if (pointer.IsTouch && leftDown)
        {
            if (_leftPanelTouchCandidate)
            {
                int dragDistance = pointer.Y - _leftPanelTouchStartY;
                if (!_isScrollingLeftPanel && Math.Abs(dragDistance) >= 8)
                {
                    _isScrollingLeftPanel = true;
                    _ignoreNextTouchClick = true;
                }
                if (_isScrollingLeftPanel)
                {
                    _leftPanelScrollOffset = Math.Clamp(_leftPanelScrollStartOffset - dragDistance, 0f, maxPanelScroll);
                }
            }
            else if (_customListTouchCandidate)
            {
                int dragDistance = pointer.Y - _customListTouchStartY;
                if (!_isScrollingCustomList && Math.Abs(dragDistance) >= 8)
                {
                    _isScrollingCustomList = true;
                    _ignoreNextTouchClick = true;
                }
                if (_isScrollingCustomList)
                {
                    _customScrollOffset = Math.Clamp(_customListScrollStartOffset - dragDistance, 0f, maxScroll);
                }
            }
        }

        bool click = pointer.IsTouch ? leftReleased : leftPressed;
        if (pointer.IsTouch && click && _ignoreNextTouchClick)
        {
            click = false;
            _ignoreNextTouchClick = false;
        }

        if (leftPressed && _editingSlider != null && !_editingSlider.ValueHitRect.Contains(cursor) && !CommitSliderInput())
        {
            return;
        }

        bool holdingExhaleBtn = leftDown && _exhaleHoldButton.Bounds.Contains(cursor);
        bool holdingStage = leftDown && layout.StageRect.Contains(cursor);
        _isMouseExhaling = holdingExhaleBtn || holdingStage;

        if (click)
        {
            foreach (UiButton btn in _buttons)
            {
                if (!btn.IsHoldAction && btn.Bounds.Contains(cursor))
                {
                    btn.OnClick();
                    break;
                }
            }
        }

        foreach (UiSlider slider in _sliders)
        {
            if (leftPressed && slider.ValueHitRect.Contains(cursor))
            {
                BeginEditSlider(slider);
                continue;
            }

            Rectangle hitArea = new(
                slider.TrackRect.X - 8,
                slider.TrackRect.Y - 6,
                slider.TrackRect.Width + 16,
                slider.TrackRect.Height + 16);

            if (leftPressed && hitArea.Contains(cursor))
            {
                slider.IsDragging = true;
            }

            if (!leftDown)
            {
                slider.IsDragging = false;
            }

            if (slider.IsDragging)
            {
                float ratio = Math.Clamp((pointer.X - slider.TrackRect.X) / (float)slider.TrackRect.Width, 0f, 1f);
                float newVal = MathHelper.Lerp(slider.Min, slider.Max, ratio);
                slider.Setter(newVal);
                _activeCustomPresetName = string.Empty;
            }
        }

        // カスタムプリセット領域のホイールスクロール＆クリック判定
        if (visibleListRect.Contains(cursor))
        {
            int wheelDelta = pointer.ScrollWheelValue - _prevPointerState.ScrollWheelValue;
            if (wheelDelta != 0)
            {
                _customScrollOffset = Math.Clamp(_customScrollOffset - wheelDelta * 0.25f, 0f, maxScroll);
            }

            if (click)
            {
                int itemWidth = listRect.Width - (maxScroll > 0f ? UiMetrics.CustomScrollbarWidth + 4 : 0);
                for (int i = 0; i < _customPresets.Count; i++)
                {
                    int itemY = listRect.Y + i * (UiMetrics.CustomItemHeight + UiMetrics.CustomItemGapY) - (int)_customScrollOffset;
                    Rectangle itemRect = new(listRect.X, itemY, itemWidth, UiMetrics.CustomItemHeight);
                    if (!itemRect.Contains(cursor))
                    {
                        continue;
                    }

                    Rectangle deleteRect = new(
                        itemRect.Right - UiMetrics.CustomDeleteButtonWidth,
                        itemRect.Y,
                        UiMetrics.CustomDeleteButtonWidth,
                        itemRect.Height);

                    if (deleteRect.Contains(cursor))
                    {
                        DeleteCustomPreset(i);
                    }
                    else
                    {
                        ApplyCustomPreset(_customPresets[i]);
                    }
                    break;
                }
            }
        }

        if (leftReleased)
        {
            _leftPanelTouchCandidate = false;
            _customListTouchCandidate = false;
            _isScrollingLeftPanel = false;
            _isScrollingCustomList = false;
        }
    }

}
