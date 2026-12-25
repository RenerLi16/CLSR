// Hands a finished research CSV to the browser's own download. Called only from a researcher's local
// page (see ReviewStudyFlow.ResearchAvailable). Nothing is sent anywhere.
mergeInto(LibraryManager.library, {
  ClsrDownloadText: function (fileNamePtr, textPtr) {
    var blob = new Blob([UTF8ToString(textPtr)], { type: 'text/csv;charset=utf-8' });
    var link = document.createElement('a');
    link.href = URL.createObjectURL(blob);
    link.download = UTF8ToString(fileNamePtr);
    document.body.appendChild(link);
    link.click();
    document.body.removeChild(link);
    setTimeout(function () { URL.revokeObjectURL(link.href); }, 10000);
  }
});
