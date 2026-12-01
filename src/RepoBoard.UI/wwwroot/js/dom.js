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
