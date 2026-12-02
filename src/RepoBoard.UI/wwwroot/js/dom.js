// Small DOM helpers Blazor cannot do on its own. Dragging taken from FerretSharp (dom.js, WP-50/WP-66 there): pointer
// events, not HTML5 drag and drop – FerretSharp's WebView sits in a composition control, which passes no OLE drag on;
// RepoBoard's HWND-based WebView2 (ADR 0020) keeps the same code.

/**
 * Drags something onto a drop target while the pointer is down (a group's header, WP-11): the target under the pointer –
 * the closest element matching the selector – gets hoverClass, root gets 'dragging'. Resolves with the target's data-drop
 * when the pointer is released over one, else null. A target with data-drop-sides (a repository's row) takes the dragged
 * one before or after it: by the half under the pointer it gets 'drop-before' or 'drop-after', and the result starts with
 * '<' or '>'.
 */
export function dragToDrop(root, pointerId, selector, hoverClass, self = null) {
  return new Promise(resolve => {
    let over = null;
    let overClass = null;
    const move = e => {
      let target = document.elementFromPoint(e.clientX, e.clientY)?.closest(selector) ?? null;
      // What is dragged is no place to drop it (code review feat/repo-order: its own row showed a line).
      if (target === self) target = null;
      let cls = hoverClass;
      if (target && 'dropSides' in target.dataset) {
        const rect = target.getBoundingClientRect();
        cls = e.clientY < rect.top + rect.height / 2 ? 'drop-before' : 'drop-after';
      }
      if (target !== over || cls !== overClass) {
        over?.classList.remove(overClass);
        target?.classList.add(cls);
        over = target;
        overClass = cls;
      }
    };
    let done = false;
    const onMove = e => ((e.buttons & 1) === 0 ? end(e) : move(e)); // the button came up unseen: no drop
    const end = e => {
      if (done) return;
      done = true;
      root.removeEventListener('pointermove', onMove);
      root.removeEventListener('pointerup', end);
      root.removeEventListener('pointercancel', end);
      root.removeEventListener('lostpointercapture', end);
      root.classList.remove('dragging');
      over?.classList.remove(overClass);
      if (root.hasPointerCapture(pointerId)) root.releasePointerCapture(pointerId);
      const drop = e.type === 'pointerup' ? over?.dataset.drop ?? null : null;
      const side = overClass === 'drop-before' ? '<' : overClass === 'drop-after' ? '>' : '';
      resolve(drop === null ? null : side + drop);
    };
    try {
      root.setPointerCapture(pointerId);
    } catch {
      // released before the capture: nothing to drag
    }
    // A button released while the call came here leaves no capture (and no exception): a later click elsewhere must not
    // drop there (FerretSharp, review of WP-50).
    if (!root.hasPointerCapture(pointerId)) {
      resolve(null);
      return;
    }
    root.classList.add('dragging');
    root.addEventListener('pointermove', onMove);
    root.addEventListener('pointerup', end);
    root.addEventListener('pointercancel', end);
    root.addEventListener('lostpointercapture', end); // the table went away, or the capture ended otherwise
  });
}

/**
 * Like dragToDrop, but only once the pointer moved `threshold` pixels with the button down: a repository's row also takes
 * clicks. Released before: resolves null without capturing, so the click goes to the row as usual.
 */
export function dragAfter(root, pointerId, startX, startY, selector, hoverClass, threshold = 5) {
  // The target the press was on is the dragged thing itself (a group's header, a repository's row).
  const self = document.elementFromPoint(startX, startY)?.closest(selector) ?? null;
  return movedAway(pointerId, startX, startY, threshold).then(moved => (moved ? dragToDrop(root, pointerId, selector, hoverClass, self) : null));
}

/** Resolves true once the pointer moved `threshold` pixels with the button down, false when it was released before. */
function movedAway(pointerId, startX, startY, threshold) {
  return new Promise(resolve => {
    const stop = () => {
      document.removeEventListener('pointermove', wait, true);
      document.removeEventListener('pointerup', release, true);
      document.removeEventListener('pointercancel', release, true);
    };
    const release = e => {
      if (e.pointerId !== pointerId) return;
      stop();
      resolve(false);
    };
    const wait = e => {
      if (e.pointerId !== pointerId) return;
      if ((e.buttons & 1) === 0) {
        release(e);
        return;
      }
      if (Math.hypot(e.clientX - startX, e.clientY - startY) < threshold) return;
      stop();
      window.getSelection()?.removeAllRanges();
      resolve(true);
    };
    document.addEventListener('pointermove', wait, true);
    document.addEventListener('pointerup', release, true);
    document.addEventListener('pointercancel', release, true);
  });
}

let doubleClickGuard = false;

/**
 * The second click of a double click on a dialog's or a menu's button that closes it lands on the board behind it: with a
 * real mouse Blazor renders between the clicks, and the second one switched on the auto-fetch of the row below (review
 * 1.3.0, A13, reproduced with Invoke-RealClick -Clicks 2). Such a click (detail 2 or more, outside a dialog or menu, soon
 * after a click inside one) goes nowhere. The same after a click on what opens the detail view (data-opens-page, WP-29): the
 * second click landed on the page drawn meanwhile (code review WP-29, K4, reproduced with a real double click). Armed once,
 * by the shell.
 */
export function guardDoubleClicks() {
  if (doubleClickGuard) return;
  doubleClickGuard = true;
  const inside = target =>
    target instanceof Element && target.closest('.dialog, .modal-backdrop, .popover, .popover-backdrop, [data-opens-page]') !== null;
  let insideAt = -Infinity;
  const watch = e => {
    if (inside(e.target)) {
      insideAt = e.timeStamp;
    } else if (e.detail >= 2 && e.timeStamp - insideAt < 600) {
      e.preventDefault();
      e.stopImmediatePropagation();
    }
  };
  // Capture on the window: before Blazor's own listeners, and before a checkbox or toggle changes itself.
  window.addEventListener('pointerdown', watch, true);
  window.addEventListener('mousedown', watch, true);
  window.addEventListener('mouseup', watch, true);
  window.addEventListener('click', watch, true);
}

/** The size of the window, for placing a right-click menu (Blazor's mouse event does not carry it; WP-27, from FerretSharp). */
export function viewportSize() {
  return [window.innerWidth, window.innerHeight];
}

/** The window's size and where the element ends (right, bottom): a "⋯" opened with the keyboard opens below it (WP-27). */
export function placeBelow(element) {
  const rect = element?.getBoundingClientRect();
  return [window.innerWidth, window.innerHeight, rect?.right ?? 0, rect?.bottom ?? 0];
}

/**
 * The keys of a menu (WP-27, from FerretSharp's menuKeys without the filter field): the menu takes the focus, so Escape
 * reaches it; ↑ ↓ – and Tab, Shift+Tab, which stay in the menu (code review WP-27, K4: Tab went on to the row's buttons
 * behind it, Enter ran them) – move the focus through its enabled entries, Enter and Space click the focused one as
 * browsers do. The menu stays in the window as its height becomes known: at `top` if it fits, else as far up as needed.
 */
export function menuKeys(id, top) {
  const menu = document.getElementById(id);
  if (!menu) return;
  menu.focus();
  menu.addEventListener('keydown', e => {
    const forward = e.key === 'ArrowDown' || (e.key === 'Tab' && !e.shiftKey);
    const back = e.key === 'ArrowUp' || (e.key === 'Tab' && e.shiftKey);
    if (e.isComposing || (!forward && !back)) return;
    e.preventDefault();
    const entries = [...menu.querySelectorAll('button:not(:disabled)')].filter(element => element.getClientRects().length > 0);
    if (entries.length === 0) return;
    const at = entries.indexOf(document.activeElement);
    const next = forward ? (at + 1) % entries.length : at <= 0 ? entries.length - 1 : at - 1;
    entries[next].focus();
    entries[next].scrollIntoView({ block: 'nearest' });
  });
  new ResizeObserver(() => {
    const height = menu.getBoundingClientRect().height;
    menu.style.top = Math.max(8, Math.min(top, window.innerHeight - height - 8)) + 'px';
  }).observe(menu);
}

/**
 * ↑ and ↓ on a file's path in a list marked data-list-keys (the changed files, a commit's files; WP-29): the focus goes to the
 * next or previous path of that list, which is clicked – its diff shows, as with the mouse. Delegated from the opened row or
 * the detail view, whose lists are drawn anew with every status. Other keys, and the keys in a field, go on as before.
 */
export function listKeys(root) {
  if (!root || root.dataset.listKeys === 'on') return;
  root.dataset.listKeys = 'on';
  root.addEventListener('keydown', e => {
    if (e.isComposing || e.altKey || e.ctrlKey || e.metaKey || (e.key !== 'ArrowDown' && e.key !== 'ArrowUp')) return;
    const path = e.target instanceof Element ? e.target.closest('.path') : null;
    const list = path?.closest('[data-list-keys]');
    if (!list) return;
    e.preventDefault();
    const paths = [...list.querySelectorAll('.path')];
    const next = paths[paths.indexOf(path) + (e.key === 'ArrowDown' ? 1 : -1)];
    if (!next) return;
    next.focus();
    next.scrollIntoView({ block: 'nearest' });
    next.click();
  }, true); // captured: the diff and commit panes keep their keys to themselves (Esc), not from this
}

/**
 * The detail view keeps the keyboard (WP-29, E2E): when a question closes, or the button that had the focus goes with the
 * status (an operation aborted), the focus falls to the body – outside the page, so Esc no longer went back. A key pressed
 * there gives the page the focus first; Escape then reaches it as if pressed on it, Tab goes on from it. Not while a
 * dialog or menu is open (they keep their keys), and gone with the page.
 */
export function pageKeys(root) {
  if (!root || root.dataset.pageKeys === 'on') return;
  root.dataset.pageKeys = 'on';
  const onKey = e => {
    if (!root.isConnected) {
      document.removeEventListener('keydown', onKey, true);
      return;
    }
    if (e.target !== document.body || e.isComposing || document.querySelector('.dialog, .popover')) return;
    root.focus({ preventScroll: true });
    if (e.key === 'Escape') {
      e.preventDefault();
      e.stopImmediatePropagation();
      root.dispatchEvent(new KeyboardEvent('keydown', { key: e.key, code: e.code, bubbles: true, cancelable: true }));
    }
  };
  document.addEventListener('keydown', onKey, true);
}
