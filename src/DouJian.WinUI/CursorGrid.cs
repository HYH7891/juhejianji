using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace DouJian
{
    /// <summary>Grid 的 ProtectedCursor 是 protected，只能在自己的子类里设置。</summary>
    public sealed class CursorGrid : Grid
    {
        public void UseCursor(InputSystemCursorShape shape)
        {
            ProtectedCursor = InputSystemCursor.Create(shape);
            // 有些 WinUI 版本在元素进入可视树时会重置光标，加载完成后再设一次。
            Loaded += (_, __) => ProtectedCursor = InputSystemCursor.Create(shape);
        }
    }
}
