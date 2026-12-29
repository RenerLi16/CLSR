// A real text area over the game canvas while a player writes an answer in a language that needs an input method.
// Unity's own browser field receives no composed text. The words go only to the game that opened the field.
mergeInto(LibraryManager.library, {
  $ClsrField: { box: null, left: 0, aim: -1, caret: 0 },

  ClsrFieldOpen__deps: ['$ClsrField'],
  ClsrFieldOpen: function (textPtr, limit) {
    var box = document.createElement('textarea');
    box.value = UTF8ToString(textPtr);
    box.maxLength = limit;
    box.lang = 'zh-Hans';
    box.autocomplete = 'off';
    box.spellcheck = false;
    box.style.cssText = 'position:fixed;inset:auto;margin:0;border:0;outline:0;resize:none;overflow:hidden;box-sizing:border-box;z-index:2147483647;' +
      'background:#0a0f13;color:#eaf0ef;font-family:"Noto Sans SC","PingFang SC","Microsoft YaHei",sans-serif;line-height:1.4;opacity:0;';
    // the game's own key handling must not see what is typed here
    ['keydown', 'keyup', 'keypress', 'paste', 'copy', 'cut', 'wheel'].forEach(function (type) {
      box.addEventListener(type, function (event) { event.stopPropagation(); });
    });
    box.addEventListener('keydown', function (event) {
      if (event.isComposing || event.keyCode === 229) return; // a candidate is being chosen
      if (event.key === 'Tab') ClsrField.left = event.shiftKey ? 3 : 2;
      else if (event.key === 'Escape') ClsrField.left = 1;
      else return;
      event.preventDefault();
    });
    document.body.appendChild(box);
    if (box.showPopover) { box.popover = 'manual'; box.showPopover(); } // above a full-screen canvas too
    ClsrField.box = box;
    ClsrField.left = 0;
    ClsrField.aim = -1;
  },

  // Fractions of the canvas, and how much of each edge is scrolled out of sight.
  ClsrFieldPlace__deps: ['$ClsrField'],
  ClsrFieldPlace: function (x, y, w, h, size, padX, padY, cutTop, cutBottom) {
    var box = ClsrField.box;
    if (!box) return;
    var at = Module['canvas'].getBoundingClientRect(), style = box.style, first = style.opacity === '0';
    style.left = at.left + x * at.width + 'px';
    style.top = at.top + y * at.height + 'px';
    style.width = w * at.width + 'px';
    style.height = h * at.height + 'px';
    style.fontSize = size * at.height + 'px';
    style.padding = padY * at.height + 'px ' + padX * at.width + 'px';
    style.clipPath = 'inset(' + cutTop * at.height + 'px 0 ' + cutBottom * at.height + 'px 0)';
    if (!first) return;
    style.opacity = '1';
    box.focus({ preventScroll: true });
    var caret = ClsrField.aim < 0 ? box.value.length : Math.min(ClsrField.aim, box.value.length);
    box.setSelectionRange(caret, caret);
  },

  // Where to go on writing in a field that was put aside. Without it, at the end.
  ClsrFieldAim__deps: ['$ClsrField'],
  ClsrFieldAim: function (caret) { ClsrField.aim = caret; },

  // Where the caret stood when the last field was closed.
  ClsrFieldCaret__deps: ['$ClsrField'],
  ClsrFieldCaret: function () { return ClsrField.caret; },

  // 0 still writing, 1 left with Escape, 2 with Tab, 3 with Shift+Tab
  ClsrFieldLeft__deps: ['$ClsrField'],
  ClsrFieldLeft: function () { return ClsrField.left; },

  ClsrFieldRead__deps: ['$ClsrField'],
  ClsrFieldRead: function () {
    var text = ClsrField.box ? ClsrField.box.value : '', size = lengthBytesUTF8(text) + 1, copy = _malloc(size);
    stringToUTF8(text, copy, size);
    return copy; // Unity frees it
  },

  // Leaving the field first commits a word that is still being composed.
  ClsrFieldClose__deps: ['$ClsrField'],
  ClsrFieldClose: function () {
    var box = ClsrField.box, text = '';
    if (box) {
      box.blur();
      text = box.value;
      ClsrField.caret = box.selectionEnd;
      ClsrField.box = null;
      box.remove();
      Module['canvas'].focus({ preventScroll: true });
    }
    var size = lengthBytesUTF8(text) + 1, copy = _malloc(size);
    stringToUTF8(text, copy, size);
    return copy;
  }
});
