var invoke = window.__bridge.invoke;
var listen = window.__bridge.listen;

var voices = [];
var logEntries = 0;
var favoriteVoices = [];
var selectedVoice = null;
var blacklistedPlayers = [];
var playerVoiceOverrides = {};
var selectedOverrideVoice = null;
var ctxMenuOpen = false;

function init() {
  checkFiles();
  setupEventListeners();
  loadSettings();
  invoke('start_pipe').catch(function () {});
}

function checkFiles() {
  invoke('check_files').then(function (status) {
    var modelEl = document.getElementById('model-status');
    var voicesEl = document.getElementById('voices-status');
    var downloadBtn = document.getElementById('download-btn');

    modelEl.textContent = status.model_exists ? 'OK (' + fmtSize(status.model_size) + ')' : 'MISSING';
    modelEl.className = 'init-value' + (status.model_exists ? ' ok' : ' missing');

    voicesEl.textContent = status.voices_exists ? 'OK (' + fmtSize(status.voices_size) + ')' : 'MISSING';
    voicesEl.className = 'init-value' + (status.voices_exists ? ' ok' : ' missing');

    if (status.model_exists && status.voices_exists) {
      downloadBtn.style.display = 'none';
      loadTts();
    } else {
      downloadBtn.style.display = 'block';
      downloadBtn.onclick = function () { startDownload(); };
    }
  }).catch(function (e) {
    var err = document.getElementById('error-display');
    if (err) { err.style.display = 'block'; err.textContent += 'checkFiles error: ' + e + '\n'; }
  });
}

function loadTts() {
  var loadingIndicator = document.getElementById('loading-indicator');
  loadingIndicator.style.display = 'flex';

  var timeout = setTimeout(function () { ttsLoaded(false); }, 15000);
  var unlisten;

  function ttsLoaded(success) {
    clearTimeout(timeout);
    if (unlisten) unlisten();
    loadingIndicator.style.display = 'none';
    if (success) {
      showCockpit();
      updateBlacklistState();
      updateVoiceOverrideState();
      invoke('get_available_voices').then(function (v) {
        voices = v;
        populateVoices(v);
      });
    }
  }

  listen('tts-loaded', function () {
    ttsLoaded(true);
  }).then(function (fn) {
    unlisten = fn;
    invoke('trigger_download').catch(function (e) {
      var err = document.getElementById('error-display');
      if (err) { err.style.display = 'block'; err.textContent += 'TTS load error: ' + e + '\n'; }
      ttsLoaded(false);
    });
  });
}

function showCockpit() {
  document.getElementById('init-screen').style.display = 'none';
  document.getElementById('cockpit').style.display = 'flex';
}

function startDownload() {
  var btn = document.getElementById('download-btn');
  var progressContainer = document.getElementById('download-progress');
  var progressFill = document.getElementById('progress-fill');
  var progressText = document.getElementById('progress-text');

  btn.disabled = true;
  progressContainer.style.display = 'flex';
  progressFill.style.setProperty('--progress', '0%');
  progressText.textContent = '0%';

  var timeout = setTimeout(function () { progressText.textContent = 'TIMEOUT'; btn.disabled = false; }, 120000);
  var unlisten;

  listen('tts-loaded', function () {
    clearTimeout(timeout);
    if (unlisten) unlisten();
    progressText.textContent = 'DONE';
    btn.disabled = false;
    showCockpit();
  }).then(function (fn) {
    unlisten = fn;
    invoke('trigger_download').catch(function (e) {
      clearTimeout(timeout);
      progressText.textContent = 'ERROR';
      btn.disabled = false;
    });
  });
}

function fmtSize(bytes) {
  if (bytes < 1024) return bytes + 'B';
  if (bytes < 1024 * 1024) return (bytes / 1024).toFixed(0) + 'KB';
  return (bytes / (1024 * 1024)).toFixed(1) + 'MB';
}

function populateVoices(voiceList) {
  voices = voiceList;
  invoke('get_favorite_voices').then(function (favorites) {
    favoriteVoices = favorites || [];
    rebuildVoiceDropdown();
  });
}

function rebuildVoiceDropdown() {
  var list = document.getElementById('voice-list');
  var triggerName = document.getElementById('voice-trigger-name');
  var triggerBadge = document.getElementById('voice-trigger-badge');
  list.innerHTML = '';

  var sorted = voices.slice().sort(function (a, b) {
    var aFav = favoriteVoices.indexOf(a.id) !== -1;
    var bFav = favoriteVoices.indexOf(b.id) !== -1;
    if (aFav && !bFav) return -1;
    if (!aFav && bFav) return 1;
    return a.name.localeCompare(b.name);
  });

  for (var i = 0; i < sorted.length; i++) {
    var v = sorted[i];
    var isFav = favoriteVoices.indexOf(v.id) !== -1;
    var item = document.createElement('div');
    item.className = 'voice-item' + (selectedVoice && selectedVoice.id === v.id ? ' active' : '');
    item.dataset.id = v.id;

    var nameEl = document.createElement('span');
    nameEl.className = 'voice-item-name';
    nameEl.textContent = v.name;
    item.appendChild(nameEl);

    var badge = document.createElement('span');
    badge.className = 'voice-item-badge' + (v.gender === 'F' ? ' female' : ' male');
    badge.textContent = v.gender;
    item.appendChild(badge);

    if (isFav) {
      var star = document.createElement('span');
      star.className = 'voice-item-star';
      star.textContent = '\u2605';
      item.appendChild(star);
    }

    item.addEventListener('click', (function (voice) {
      return function () {
        selectVoice(voice);
      };
    })(v));

    list.appendChild(item);
  }

  if (selectedVoice) {
    triggerName.textContent = selectedVoice.name;
    triggerBadge.textContent = selectedVoice.gender;
    triggerBadge.className = 'voice-trigger-badge' + (selectedVoice.gender === 'F' ? ' female' : ' male');
    updateFavoriteBtn(selectedVoice.id);
  } else {
    invoke('get_current_voice').then(function (voiceId) {
      var found = voices.find(function (v) { return v.id === voiceId; });
      if (found) {
        selectVoice(found);
      } else if (voices.length > 0) {
        selectVoice(voices[0]);
      } else {
        updateFavoriteBtn(null);
      }
    });
  }
}

function selectVoice(voice) {
  selectedVoice = voice;
  var triggerName = document.getElementById('voice-trigger-name');
  var triggerBadge = document.getElementById('voice-trigger-badge');
  triggerName.textContent = voice.name;
  triggerBadge.textContent = voice.gender;
  triggerBadge.className = 'voice-trigger-badge' + (voice.gender === 'F' ? ' female' : ' male');

  var items = document.querySelectorAll('.voice-item');
  for (var i = 0; i < items.length; i++) {
    items[i].classList.toggle('active', items[i].dataset.id === voice.id);
  }

  invoke('set_voice', { voice: voice.id });
  updateFavoriteBtn(voice.id);
  closeDropdown();
}

function updateFavoriteBtn(voiceId) {
  var btn = document.getElementById('favorite-btn');
  var isFav = voiceId && favoriteVoices.indexOf(voiceId) !== -1;
  btn.textContent = isFav ? '\u2605' : '\u2606';
  btn.className = 'favorite-btn' + (isFav ? ' filled' : '');
  btn.title = isFav ? 'Remove from favorites' : 'Add to favorites';
}

function setupEventListeners() {
  document.getElementById('voice-trigger').addEventListener('click', function () {
    toggleDropdown();
  });

  document.getElementById('voice-dropdown').addEventListener('blur', function () {
    closeDropdown();
  });

  document.addEventListener('click', function (e) {
    var dd = document.getElementById('voice-dropdown');
    if (!dd.contains(e.target)) {
      closeDropdown();
    }
  });

  document.getElementById('favorite-btn').addEventListener('click', function () {
    if (!selectedVoice) return;
    var voiceId = selectedVoice.id;
    invoke('toggle_favorite_voice', { voice: voiceId }).then(function (nowFav) {
      if (nowFav) {
        favoriteVoices.push(voiceId);
      } else {
        var idx = favoriteVoices.indexOf(voiceId);
        if (idx !== -1) favoriteVoices.splice(idx, 1);
      }
      rebuildVoiceDropdown();
    });
  });

  var slider = document.getElementById('speed-slider');
  slider.addEventListener('input', function (e) {
    var val = parseFloat(e.target.value);
    document.getElementById('speed-value').textContent = val.toFixed(1) + 'x';
    invoke('set_speed', { speed: val });
  });

  var volSlider = document.getElementById('volume-slider');
  volSlider.addEventListener('input', function (e) {
    var val = parseFloat(e.target.value);
    document.getElementById('volume-value').textContent = val.toFixed(1);
    invoke('set_volume', { volume: val });
  });

  var zoomSlider = document.getElementById('zoom-slider');
  zoomSlider.addEventListener('input', function (e) {
    var val = parseFloat(e.target.value);
    document.getElementById('zoom-value').textContent = val.toFixed(1) + 'x';
    document.getElementById('app').style.zoom = val;
    invoke('set_ui_scale', { scale: val });
  });

  document.getElementById('test-btn').addEventListener('click', function () {
    var input = document.getElementById('test-input');
    var text = input.value.trim();
    if (!text) return;
    invoke('test_voice', { text: text });
    addLog('test', 'You', text, selectedVoice ? selectedVoice.id : '');
    input.value = '';
  });

  document.getElementById('test-input').addEventListener('keydown', function (e) {
    if (e.key === 'Enter') document.getElementById('test-btn').click();
  });

  listen('pipe-status', function (event) {
    var connected = event.payload.connected;
    document.getElementById('status-dot').className = 'status-indicator' + (connected ? ' connected' : '');
    document.getElementById('status-text').textContent = connected ? 'CONNECTED' : 'DISCONNECTED';
  });

  listen('chat-message', function (event) {
    addLog(event.payload.msg_type, event.payload.player, event.payload.message, event.payload.voice);
  });

  listen('queue-update', function (event) {
    var badge = document.getElementById('queue-badge');
    var depth = event.payload.depth;
    if (depth > 0) {
      badge.style.display = 'inline';
      badge.textContent = 'Q:' + depth;
    } else {
      badge.style.display = 'none';
    }
  });

  listen('download-progress', function (event) {
    var progressFill = document.getElementById('progress-fill');
    var progressText = document.getElementById('progress-text');
    var p = event.payload;
    var pct = p.total > 0 ? Math.round((p.downloaded / p.total) * 100) : 0;
    progressFill.style.setProperty('--progress', pct + '%');
    progressText.textContent = pct + '% ' + p.file;
  });

  document.getElementById('log').addEventListener('contextmenu', function (e) {
    var entry = e.target.closest('.log-entry');
    if (!entry) return;
    e.preventDefault();
    var playerEl = entry.querySelector('.player');
    if (!playerEl) return;
    var player = playerEl.textContent;
    showContextMenu(e.clientX, e.clientY, player);
  });

  document.getElementById('ctx-blacklist-action').addEventListener('click', function () {
    var player = this.getAttribute('data-player');
    if (!player) return;
    invoke('toggle_blacklist_player', { player: player }).then(function (nowBlacklisted) {
      updateBlacklistState();
    });
    hideContextMenu();
  });

  document.getElementById('ctx-voice-override-action').addEventListener('click', function () {
    var player = this.getAttribute('data-player');
    if (!player) return;
    hideContextMenu();
    openVoiceOverrideModal(player);
  });

  document.addEventListener('click', function (e) {
    if (ctxMenuOpen && !e.target.closest('#context-menu')) {
      hideContextMenu();
    }
  });

  document.addEventListener('keydown', function (e) {
    if (e.key === 'Escape' && ctxMenuOpen) {
      hideContextMenu();
    }
  });

  document.getElementById('manage-blacklist-btn').addEventListener('click', function () {
    openBlacklistModal();
  });

  document.getElementById('blacklist-modal-close').addEventListener('click', function () {
    closeBlacklistModal();
  });

  document.getElementById('blacklist-modal').addEventListener('click', function (e) {
    if (e.target === this) closeBlacklistModal();
  });

  document.getElementById('manage-overrides-btn').addEventListener('click', function () {
    openOverridesManageModal();
  });

  document.getElementById('overrides-manage-close').addEventListener('click', function () {
    closeOverridesManageModal();
  });

  document.getElementById('overrides-manage-modal').addEventListener('click', function (e) {
    if (e.target === this) closeOverridesManageModal();
  });

  document.getElementById('voice-override-modal-close').addEventListener('click', function () {
    closeVoiceOverrideModal();
  });

  document.getElementById('voice-override-modal').addEventListener('click', function (e) {
    if (e.target === this) closeVoiceOverrideModal();
  });

  document.getElementById('override-voice-trigger').addEventListener('click', function () {
    toggleOverrideDropdown();
  });

  document.addEventListener('click', function (e) {
    var dd = document.getElementById('override-voice-select');
    if (dd && !dd.contains(e.target)) {
      closeOverrideDropdown();
    }
  });

  document.getElementById('apply-override-btn').addEventListener('click', function () {
    var player = document.getElementById('override-player-name').textContent;
    if (!player || !selectedOverrideVoice) return;
    invoke('set_player_voice_override', { player: player, voice: selectedOverrideVoice }).then(function () {
      updateVoiceOverrideState();
      closeVoiceOverrideModal();
    });
  });

  document.getElementById('remove-override-btn').addEventListener('click', function () {
    var player = document.getElementById('override-player-name').textContent;
    if (!player) return;
    invoke('remove_player_voice_override', { player: player }).then(function () {
      updateVoiceOverrideState();
      closeVoiceOverrideModal();
    });
  });

  listen('error', function (event) {
    addLog('error', 'Error', event.payload.message, '');
  });
}

function showContextMenu(x, y, player) {
  var menu = document.getElementById('context-menu');
  var action = document.getElementById('ctx-blacklist-action');
  var isBlacklisted = blacklistedPlayers.indexOf(player) !== -1;
  action.textContent = isBlacklisted ? 'UNBLACKLIST ' + player : 'BLACKLIST ' + player;
  action.setAttribute('data-player', player);

  var overrideAction = document.getElementById('ctx-voice-override-action');
  var hasOverride = playerVoiceOverrides.hasOwnProperty(player);
  overrideAction.textContent = hasOverride ? 'CHANGE OVERRIDE ' + player : 'VOICE OVERRIDE ' + player;
  overrideAction.setAttribute('data-player', player);

  menu.style.display = 'block';

  var rect = menu.getBoundingClientRect();
  var maxX = window.innerWidth - rect.width - 4;
  var maxY = window.innerHeight - rect.height - 4;
  var posX = Math.min(x, maxX);
  var posY = Math.min(y, maxY);
  posX = Math.max(4, posX);
  posY = Math.max(4, posY);

  menu.style.left = posX + 'px';
  menu.style.top = posY + 'px';
  ctxMenuOpen = true;
}

function hideContextMenu() {
  document.getElementById('context-menu').style.display = 'none';
  ctxMenuOpen = false;
}

function openBlacklistModal() {
  var modal = document.getElementById('blacklist-modal');
  var body = document.getElementById('blacklist-modal-body');
  modal.style.display = 'flex';

  if (blacklistedPlayers.length === 0) {
    body.innerHTML = '<div class="blacklist-empty">NO BLACKLISTED PLAYERS</div>';
    return;
  }

  body.innerHTML = '';
  for (var i = 0; i < blacklistedPlayers.length; i++) {
    var item = document.createElement('div');
    item.className = 'blacklist-item';
    item.innerHTML = '<span class="blacklist-player-name">' + blacklistedPlayers[i] + '</span>';
    var rmBtn = document.createElement('button');
    rmBtn.className = 'blacklist-remove-btn';
    rmBtn.textContent = '✕';
    rmBtn.title = 'Remove from blacklist';
    (function (player) {
      rmBtn.addEventListener('click', function () {
        invoke('toggle_blacklist_player', { player: player }).then(function () {
          updateBlacklistState(openBlacklistModal);
        });
      });
    })(blacklistedPlayers[i]);
    item.appendChild(rmBtn);
    body.appendChild(item);
  }
}

function closeBlacklistModal() {
  document.getElementById('blacklist-modal').style.display = 'none';
}

function openVoiceOverrideModal(player) {
  document.getElementById('override-player-name').textContent = player;
  var currentOverride = playerVoiceOverrides[player] || null;
  var removeBtn = document.getElementById('remove-override-btn');
  removeBtn.style.display = currentOverride ? 'block' : 'none';
  var modal = document.getElementById('voice-override-modal');
  modal.style.display = 'flex';
  rebuildOverrideVoiceList(currentOverride);
}

function closeVoiceOverrideModal() {
  document.getElementById('voice-override-modal').style.display = 'none';
}

function rebuildOverrideVoiceList(selectedId) {
  var triggerName = document.getElementById('override-voice-name');
  var triggerBadge = document.getElementById('override-voice-badge');
  var list = document.getElementById('override-voice-list');
  list.innerHTML = '';

  if (!selectedId && voices.length > 0) {
    selectedId = voices[0].id;
  }

  selectedOverrideVoice = selectedId;

  var found = null;
  for (var i = 0; i < voices.length; i++) {
    if (voices[i].id === selectedId) { found = voices[i]; break; }
  }
  if (found) {
    triggerName.textContent = found.name;
    triggerBadge.textContent = found.gender;
    triggerBadge.className = 'voice-trigger-badge' + (found.gender === 'F' ? ' female' : ' male');
  }

  for (var i = 0; i < voices.length; i++) {
    var v = voices[i];
    var item = document.createElement('div');
    item.className = 'voice-item' + (v.id === selectedId ? ' active' : '');
    item.dataset.id = v.id;

    var nameEl = document.createElement('span');
    nameEl.className = 'voice-item-name';
    nameEl.textContent = v.name;
    item.appendChild(nameEl);

    var badge = document.createElement('span');
    badge.className = 'voice-item-badge' + (v.gender === 'F' ? ' female' : ' male');
    badge.textContent = v.gender;
    item.appendChild(badge);

    (function (voice) {
      item.addEventListener('click', function () {
        selectOverrideVoice(voice);
      });
    })(v);

    list.appendChild(item);
  }
}

function selectOverrideVoice(voice) {
  selectedOverrideVoice = voice.id;
  var triggerName = document.getElementById('override-voice-name');
  var triggerBadge = document.getElementById('override-voice-badge');
  triggerName.textContent = voice.name;
  triggerBadge.textContent = voice.gender;
  triggerBadge.className = 'voice-trigger-badge' + (voice.gender === 'F' ? ' female' : ' male');

  var items = document.querySelectorAll('#override-voice-list .voice-item');
  for (var i = 0; i < items.length; i++) {
    items[i].classList.toggle('active', items[i].dataset.id === voice.id);
  }

  closeOverrideDropdown();
}

function toggleOverrideDropdown() {
  var dd = document.getElementById('override-voice-select');
  dd.classList.toggle('open');
}

function closeOverrideDropdown() {
  document.getElementById('override-voice-select').classList.remove('open');
}

function openOverridesManageModal() {
  var modal = document.getElementById('overrides-manage-modal');
  var body = document.getElementById('overrides-manage-body');
  modal.style.display = 'flex';

  var keys = Object.keys(playerVoiceOverrides);
  if (keys.length === 0) {
    body.innerHTML = '<div class="blacklist-empty">NO VOICE OVERRIDES</div>';
    return;
  }

  body.innerHTML = '';
  for (var i = 0; i < keys.length; i++) {
    var playerName = keys[i];
    var voiceId = playerVoiceOverrides[playerName];
    var voiceName = voiceId;
    for (var j = 0; j < voices.length; j++) {
      if (voices[j].id === voiceId) { voiceName = voices[j].name; break; }
    }

    var item = document.createElement('div');
    item.className = 'blacklist-item';
    var nameSpan = document.createElement('span');
    nameSpan.className = 'override-player-name';
    nameSpan.textContent = playerName;
    item.appendChild(nameSpan);
    var voiceSpan = document.createElement('span');
    voiceSpan.className = 'override-voice-name';
    voiceSpan.textContent = voiceName;
    item.appendChild(voiceSpan);
    var rmBtn = document.createElement('button');
    rmBtn.className = 'blacklist-remove-btn';
    rmBtn.textContent = '\u2715';
    rmBtn.title = 'Remove override';
    (function (p) {
      rmBtn.addEventListener('click', function () {
        invoke('remove_player_voice_override', { player: p }).then(function () {
          updateVoiceOverrideState(openOverridesManageModal);
        });
      });
    })(playerName);
    item.appendChild(rmBtn);
    body.appendChild(item);
  }
}

function closeOverridesManageModal() {
  document.getElementById('overrides-manage-modal').style.display = 'none';
}

function updateBlacklistState(callback) {
  invoke('get_blacklisted_players').then(function (list) {
    blacklistedPlayers = list || [];
    document.getElementById('blacklist-count').textContent = blacklistedPlayers.length;
    if (blacklistedPlayers.length > 0) {
      document.getElementById('blacklist-count').className = 'comms-value has-blacklist';
    } else {
      document.getElementById('blacklist-count').className = 'comms-value';
    }
    if (callback) callback();
  });
}

function updateVoiceOverrideState(callback) {
  invoke('get_player_voice_overrides').then(function (overrides) {
    playerVoiceOverrides = overrides || {};
    var count = Object.keys(playerVoiceOverrides).length;
    document.getElementById('override-count').textContent = count;
    if (count > 0) {
      document.getElementById('override-count').className = 'comms-value has-blacklist';
    } else {
      document.getElementById('override-count').className = 'comms-value';
    }
    if (callback) callback();
  });
}

function toggleDropdown() {
  var dd = document.getElementById('voice-dropdown');
  dd.classList.toggle('open');
  if (dd.classList.contains('open')) {
    dd.focus();
  }
}

function closeDropdown() {
  document.getElementById('voice-dropdown').classList.remove('open');
}

function loadSettings() {
  invoke('get_speed').then(function (speed) {
    document.getElementById('speed-slider').value = speed;
    document.getElementById('speed-value').textContent = speed.toFixed(1) + 'x';
  });
  invoke('get_volume').then(function (volume) {
    document.getElementById('volume-slider').value = volume;
    document.getElementById('volume-value').textContent = volume.toFixed(1);
  });
  invoke('get_ui_scale').then(function (scale) {
    document.getElementById('zoom-slider').value = scale;
    document.getElementById('zoom-value').textContent = scale.toFixed(1) + 'x';
    document.getElementById('app').style.zoom = scale;
  });
}

function addLog(type, player, message, voice) {
  var log = document.getElementById('log');
  var empty = log.querySelector('.log-empty');
  if (empty) empty.remove();

  var entry = document.createElement('div');
  entry.className = 'log-entry';

  var header = document.createElement('div');
  header.className = 'log-header';

  var time = document.createElement('span');
  time.className = 'time';
  time.textContent = new Date().toLocaleTimeString();
  header.appendChild(time);

  if (player) {
    var p = document.createElement('span');
    p.className = 'player';
    p.textContent = player;
    header.appendChild(p);
  }

  var msg = document.createElement('div');
  msg.className = 'message';
  msg.textContent = message;

  entry.appendChild(header);
  entry.appendChild(msg);

  if (player && voice) {
    var voiceName = voice;
    for (var i = 0; i < voices.length; i++) {
      if (voices[i].id === voice) {
        voiceName = voices[i].name;
        break;
      }
    }
    var voiceRow = document.createElement('div');
    voiceRow.className = 'log-voice-row';
    voiceRow.textContent = voiceName;
    entry.appendChild(voiceRow);
  }

  log.appendChild(entry);
  log.scrollTop = log.scrollHeight;

  logEntries++;
  if (logEntries > 200) {
    log.removeChild(log.firstChild);
  }
}

document.addEventListener('DOMContentLoaded', init);
