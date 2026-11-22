// Haptic pulse for the WebGL build (Android Chrome supports navigator.vibrate; others ignore it).
mergeInto(LibraryManager.library, {
  DeadDropVibrate: function (ms) {
    try { if (navigator.vibrate) navigator.vibrate(ms); } catch (e) {}
  }
});
