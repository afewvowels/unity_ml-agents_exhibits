// Lets an exhibit tell the web page what it's doing.
// The page sets window.onExhibitStatus = function (text) { ... }
mergeInto(LibraryManager.library, {
  ExhibitStatus: function (ptr) {
    var text = UTF8ToString(ptr);
    if (typeof window.onExhibitStatus === "function") {
      try { window.onExhibitStatus(text); } catch (e) { console.warn(e); }
    }
  }
});
