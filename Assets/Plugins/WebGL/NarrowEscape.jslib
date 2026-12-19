mergeInto(LibraryManager.library, {
  // 浏览器窗口 CSS 尺寸（给 C# 侧把 Builda 的 safeArea / capsuleMenuRect 的
  // CSS 像素换算成画布坐标用；Unity 的触摸/Screen 坐标是画布像素）。
  NarrowEscape_CssWidth: function () {
    return (window.innerWidth || document.documentElement.clientWidth || 0) | 0;
  },
  NarrowEscape_CssHeight: function () {
    return (window.innerHeight || document.documentElement.clientHeight || 0) | 0;
  }
});
