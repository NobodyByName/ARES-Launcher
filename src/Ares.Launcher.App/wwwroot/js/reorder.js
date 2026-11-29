// Drag-to-reorder for the server list. The grabbed row lifts and follows the pointer, the other rows slide out of its
// way (rows of any height), and on release it settles into its slot; then the page saves the new order (MoveProfile) and re-renders the
// list, and the slide offsets are cleared in the same frame the rows move. Arrow keys on a handle move by one.
(() => {
    const slideMs = 180;
    const scrollEdge = 48;
    let owner = null;
    let attached = false;
    let drag = null;

    const rowsOf = list => [...list.children].filter(c => c.classList.contains("server-row"));

    function begin(e) {
        const handle = e.target.closest(".drag-handle");
        const row = handle?.closest(".server-row");
        if (!row || e.button !== 0 || !owner || drag) {
            return;
        }

        e.preventDefault();
        const list = row.parentElement;
        const rows = rowsOf(list);
        const scroller = list.closest("main") ?? document.scrollingElement;
        const boxes = rows.map(r => {
            const b = r.getBoundingClientRect();
            return { top: b.top + scroller.scrollTop, height: b.height };
        });
        const from = rows.indexOf(row);
        drag = {
            handle, row, list, rows, boxes, scroller, from, to: from,
            gap: rows.length > 1 ? boxes[1].top - (boxes[0].top + boxes[0].height) : 0,
            startY: e.clientY + scroller.scrollTop,
            clientY: e.clientY,
            pointerId: e.pointerId,
            frame: 0,
        };
        handle.setPointerCapture(e.pointerId);
        handle.addEventListener("pointermove", move);
        handle.addEventListener("pointerup", drop);
        handle.addEventListener("pointercancel", drop);
        document.body.dataset.dragging = "";
        rows.forEach(r => r.dataset.drag = r === row ? "lifted" : "sliding");
        drag.frame = requestAnimationFrame(autoScroll);
    }

    function layout() {
        const d = drag;
        const own = d.boxes[d.from];
        const first = d.boxes[0];
        const last = d.boxes[d.boxes.length - 1];
        const dy = Math.max(first.top - own.top,
            Math.min(last.top + last.height - own.top - own.height, d.clientY + d.scroller.scrollTop - d.startY));
        d.row.style.transform = `translateY(${dy}px)`;
        // The leading edge decides: a row moves out of the way once the dragged row's top (going up) or bottom
        // (going down) passes its middle, so a tall row can pass a short one even at the ends of the list.
        const top = own.top + dy;
        const bottom = top + own.height;
        const shift = own.height + d.gap;
        let to = d.from;
        d.rows.forEach((r, i) => {
            if (i === d.from) {
                return;
            }

            const mid = d.boxes[i].top + d.boxes[i].height / 2;
            let offset = 0;
            if (i < d.from && top < mid) {
                offset = shift;
                to--;
            } else if (i > d.from && bottom > mid) {
                offset = -shift;
                to++;
            }

            r.style.transform = offset ? `translateY(${offset}px)` : "";
        });
        d.to = to;
    }

    function move(e) {
        if (drag) {
            drag.clientY = e.clientY;
            layout();
        }
    }

    function autoScroll() {
        if (!drag) {
            return;
        }

        const r = drag.scroller.getBoundingClientRect();
        const speed = drag.clientY < r.top + scrollEdge ? -(r.top + scrollEdge - drag.clientY)
            : drag.clientY > r.bottom - scrollEdge ? drag.clientY - (r.bottom - scrollEdge) : 0;
        if (speed !== 0) {
            drag.scroller.scrollTop += Math.round(speed / 4);
            layout();
        }

        drag.frame = requestAnimationFrame(autoScroll);
    }

    function drop() {
        const d = drag;
        if (!d) {
            return;
        }

        drag = null;
        cancelAnimationFrame(d.frame);
        d.handle.removeEventListener("pointermove", move);
        d.handle.removeEventListener("pointerup", drop);
        d.handle.removeEventListener("pointercancel", drop);
        if (d.handle.hasPointerCapture(d.pointerId)) {
            d.handle.releasePointerCapture(d.pointerId);
        }

        delete document.body.dataset.dragging;
        let offset = 0;
        for (let i = d.from + 1; i <= d.to; i++) {
            offset += d.boxes[i].height + d.gap;
        }

        for (let i = d.to; i < d.from; i++) {
            offset -= d.boxes[i].height + d.gap;
        }

        d.row.dataset.drag = "settling";
        d.row.style.transform = `translateY(${offset}px)`;
        setTimeout(() => settle(d), slideMs);
    }

    function settle(d) {
        const reset = () => {
            d.rows.forEach(r => {
                r.style.transition = "none";
                r.style.transform = "";
                delete r.dataset.drag;
            });
            requestAnimationFrame(() => d.rows.forEach(r => r.style.transition = ""));
        };
        if (d.to === d.from) {
            reset();
            return;
        }

        // The page re-renders the list in the new order; clear the offsets in the same frame the rows move.
        let timer = 0;
        const observer = new MutationObserver(() => {
            observer.disconnect();
            clearTimeout(timer);
            reset();
        });
        observer.observe(d.list, { childList: true });
        timer = setTimeout(() => {
            observer.disconnect();
            reset();
        }, 1500);
        owner.invokeMethodAsync("MoveProfile", d.row.dataset.id, d.to).catch(() => {
            observer.disconnect();
            clearTimeout(timer);
            reset();
        });
    }

    function key(e) {
        const handle = e.target.closest?.(".drag-handle");
        const row = handle?.closest(".server-row");
        if (!row || !owner || drag || (e.key !== "ArrowUp" && e.key !== "ArrowDown")) {
            return;
        }

        e.preventDefault();
        const index = rowsOf(row.parentElement).indexOf(row) + (e.key === "ArrowUp" ? -1 : 1);
        owner.invokeMethodAsync("MoveProfile", row.dataset.id, index);
    }

    window.aresReorder = {
        attach(page) {
            owner = page;
            if (!attached) {
                attached = true;
                document.addEventListener("pointerdown", begin);
                document.addEventListener("keydown", key);
            }
        },
    };
})();
