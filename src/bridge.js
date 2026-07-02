window.__bridge = {
  invoke: function (cmd, args) {
    return window.__TAURI_INTERNALS__.invoke(cmd, args || {});
  },

  listen: function (event, handler) {
    var self = this;
    var cb = window.__TAURI_INTERNALS__.transformCallback(handler);
    return self.invoke('plugin:event|listen', {
      event: event,
      target: { kind: 'Any' },
      handler: cb
    }).then(function (eventId) {
      return function () {
        if (window.__TAURI_EVENT_PLUGIN_INTERNALS__) {
          window.__TAURI_EVENT_PLUGIN_INTERNALS__.unregisterListener(event, eventId);
        }
        self.invoke('plugin:event|unlisten', { event: event, eventId: eventId });
      };
    });
  }
};
