// What the online rooms need from the browser and Unity does not offer: this tab's own storage for the seat's key,
// secure random numbers, the clipboard, a real input for the room code, and a sign of life while the tab is hidden.
// Nothing here goes to a page address, a cookie, local storage or a log.
mergeInto(LibraryManager.library, {
  $ClsrRoom: {
    KEY: 'clsr.room.seat', box: null, left: 0, copied: 0, presence: null, listening: false,
    text: function (value) {
      var size = lengthBytesUTF8(value) + 1, copy = _malloc(size);
      stringToUTF8(value, copy, size);
      return copy; // Unity frees it
    },
    // The game's own loop stands still in a hidden tab. This short request says that the player is still there; it never
    // brings a snapshot and never answers for the player. The service holds it for some seconds, so no timer is needed.
    beat: function (seat) {
      if (ClsrRoom.presence !== seat || document.visibilityState !== 'hidden' || seat.busy) return;
      seat.busy = true;
      var again = function (wait) {
        seat.busy = false;
        setTimeout(function () { ClsrRoom.beat(seat); }, wait);
      };
      fetch(seat.url, {
        method: 'POST', cache: 'no-store', credentials: 'omit', redirect: 'error', referrerPolicy: 'no-referrer',
        headers: { 'Content-Type': 'application/json', 'Authorization': 'Bearer ' + seat.credential },
        body: JSON.stringify({ lease: seat.lease, cursor: 0, full: false, presence: true })
      }).then(function (reply) {
        if (reply.status === 401 || reply.status === 409 || reply.status === 410) { seat.busy = false; return; } // replaced or over: the game finds out itself
        again(reply.ok ? 250 : 3000);
      }, function () { again(3000); });
    }
  },

  // An empty value removes the entry. 0: this browser gives the page no storage.
  ClsrRoomStore__deps: ['$ClsrRoom'],
  ClsrRoomStore: function (valuePtr) {
    var value = UTF8ToString(valuePtr);
    try {
      if (value) sessionStorage.setItem(ClsrRoom.KEY, value);
      else sessionStorage.removeItem(ClsrRoom.KEY);
      return 1;
    } catch (problem) { return 0; }
  },

  ClsrRoomStored__deps: ['$ClsrRoom'],
  ClsrRoomStored: function () {
    var value = '';
    try { value = sessionStorage.getItem(ClsrRoom.KEY) || ''; } catch (problem) { }
    return ClsrRoom.text(value);
  },

  ClsrRoomRandom__deps: ['$ClsrRoom'],
  ClsrRoomRandom: function (bytes) {
    var numbers = new Uint8Array(bytes), hex = '';
    if (!window.crypto || !window.crypto.getRandomValues) return ClsrRoom.text('');
    window.crypto.getRandomValues(numbers);
    for (var i = 0; i < bytes; i++) hex += (numbers[i] + 256).toString(16).slice(1);
    return ClsrRoom.text(hex);
  },

  ClsrRoomPresence__deps: ['$ClsrRoom'],
  ClsrRoomPresence: function (urlPtr, credentialPtr, leasePtr) {
    var url = UTF8ToString(urlPtr);
    ClsrRoom.presence = url ? { url: url, credential: UTF8ToString(credentialPtr), lease: UTF8ToString(leasePtr), busy: false } : null;
    if (!ClsrRoom.listening) {
      ClsrRoom.listening = true;
      document.addEventListener('visibilitychange', function () { if (ClsrRoom.presence) ClsrRoom.beat(ClsrRoom.presence); });
    }
    if (ClsrRoom.presence) ClsrRoom.beat(ClsrRoom.presence);
  },

  // ----- copying the room code: 0 waiting, 1 copied, 2 not possible here
  ClsrRoomCopy__deps: ['$ClsrRoom'],
  ClsrRoomCopy: function (textPtr) {
    var text = UTF8ToString(textPtr);
    ClsrRoom.copied = 0;
    var byHand = function () {
      var area = document.createElement('textarea');
      area.value = text;
      area.style.cssText = 'position:fixed;left:0;top:0;width:1px;height:1px;opacity:0;';
      document.body.appendChild(area);
      area.select();
      var done = false;
      try { done = document.execCommand('copy'); } catch (problem) { }
      area.remove();
      Module['canvas'].focus({ preventScroll: true });
      ClsrRoom.copied = done ? 1 : 2;
    };
    if (!navigator.clipboard || !navigator.clipboard.writeText) { byHand(); return; }
    navigator.clipboard.writeText(text).then(function () { ClsrRoom.copied = 1; }, byHand);
  },

  ClsrRoomCopyState__deps: ['$ClsrRoom'],
  ClsrRoomCopyState: function () { return ClsrRoom.copied; },

  // ----- one input over the canvas. Entering: invisible over the six digits the game draws, so paste, the phone keyboard
  // and assistive tools work. Reading: the visible code, only to be selected.
  ClsrRoomFieldOpen__deps: ['$ClsrRoom'],
  ClsrRoomFieldOpen: function (textPtr, labelPtr, reading) {
    if (ClsrRoom.box) ClsrRoom.box.remove();
    var box = document.createElement('input');
    box.type = 'text';
    box.inputMode = 'numeric';
    box.autocomplete = 'off';
    box.spellcheck = false;
    box.readOnly = !!reading;
    box.value = UTF8ToString(textPtr);
    box.setAttribute('aria-label', UTF8ToString(labelPtr));
    box.style.cssText = 'position:fixed;inset:auto;margin:0;border:0;padding:0;outline:0;box-sizing:border-box;z-index:2147483647;text-align:center;font-family:monospace;' +
      (reading ? 'background:transparent;color:#eaf0ef;font-weight:600;letter-spacing:.5em;text-indent:.5em;text-shadow:0 1px 3px #05080b;' : 'background:transparent;color:transparent;caret-color:transparent;opacity:.01;');
    ['keydown', 'keyup', 'keypress', 'paste', 'copy', 'cut', 'wheel'].forEach(function (type) {
      box.addEventListener(type, function (event) { event.stopPropagation(); });
    });
    box.addEventListener('keydown', function (event) {
      if (event.key === 'Enter') ClsrRoom.left = 1;
      else if (event.key === 'Escape') ClsrRoom.left = 2;
      else if (event.key === 'Tab') ClsrRoom.left = event.shiftKey ? 4 : 3;
      else return;
      event.preventDefault();
    });
    document.body.appendChild(box);
    if (box.showPopover) { box.popover = 'manual'; box.showPopover(); } // above a full-screen canvas too
    ClsrRoom.box = box;
    ClsrRoom.left = 0;
    box.focus({ preventScroll: true });
    if (reading) box.select();
  },

  // Fractions of the canvas.
  ClsrRoomFieldPlace__deps: ['$ClsrRoom'],
  ClsrRoomFieldPlace: function (x, y, w, h, size) {
    if (!ClsrRoom.box) return;
    var at = Module['canvas'].getBoundingClientRect(), style = ClsrRoom.box.style;
    style.left = at.left + x * at.width + 'px';
    style.top = at.top + y * at.height + 'px';
    style.width = w * at.width + 'px';
    style.height = h * at.height + 'px';
    style.fontSize = Math.max(16, size * at.height) + 'px'; // smaller text makes some phones zoom the page
  },

  ClsrRoomFieldRead__deps: ['$ClsrRoom'],
  ClsrRoomFieldRead: function () { return ClsrRoom.text(ClsrRoom.box ? ClsrRoom.box.value : ''); },

  ClsrRoomFieldWrite__deps: ['$ClsrRoom'],
  ClsrRoomFieldWrite: function (textPtr) { if (ClsrRoom.box) ClsrRoom.box.value = UTF8ToString(textPtr); },

  ClsrRoomFieldFocused__deps: ['$ClsrRoom'],
  ClsrRoomFieldFocused: function () { return ClsrRoom.box && document.activeElement === ClsrRoom.box ? 1 : 0; },

  // 0 still in the field, 1 Enter, 2 Escape, 3 Tab, 4 Shift+Tab. Reading it clears it.
  ClsrRoomFieldLeft__deps: ['$ClsrRoom'],
  ClsrRoomFieldLeft: function () { var left = ClsrRoom.left; ClsrRoom.left = 0; return left; },

  ClsrRoomFieldClose__deps: ['$ClsrRoom'],
  ClsrRoomFieldClose: function () {
    if (!ClsrRoom.box) return;
    ClsrRoom.box.remove();
    ClsrRoom.box = null;
    Module['canvas'].focus({ preventScroll: true });
  }
});
