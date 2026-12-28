"use strict";
/* 사진 옮기기 — 화면 동작. 요구사항 번호(E·S·T·M)는 REQUIREMENTS.md 기준. */

const $ = id => document.getElementById(id);
const esc = s => String(s ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
const WEEK = ["일", "월", "화", "수", "목", "금", "토"];
const KIND = { cam: "카메라", kakao: "카톡", shot: "스크린샷", video: "동영상", etc: "사진" };
const KIND_ORDER = ["cam", "kakao", "shot", "video", "etc"];
const DBL_MS = 700;                          // S7: Windows 기본 500ms보다 넉넉하게
const sameDir = (a, b) => (a || "").toLowerCase() === (b || "").toLowerCase();
const mb = b => b >= 1e9 ? (b / 1e9).toFixed(1) + "GB" : b >= 1e6 ? Math.round(b / 1e6) + "MB" : Math.max(1, Math.round(b / 1e3)) + "KB";
const nowMs = () => performance.now();

/* ================= C# 과 주고받기 ================= */
let seq = 0;
const pending = new Map();
const host = window.chrome?.webview;
function call(t, args = {}) {
  return new Promise((resolve, reject) => {
    const id = ++seq;
    pending.set(id, { resolve, reject });
    host.postMessage({ id, t, ...args });
  });
}
host.addEventListener("message", e => {
  const m = e.data;
  if (m.re) {
    const p = pending.get(m.re); pending.delete(m.re);
    if (!p) return;
    m.error ? p.reject(new Error(m.error)) : p.resolve(m.data);
  } else onEvent(m);
});

/* ================= 상태 ================= */
let state = "none";            // none | locked | reading | ready
let device = null;             // { id, name }
let done = false;
const items = new Map();       // 폰 사진 id → item
const selected = new Set();
let favs = [];                 // [{ path, name }] — 이 폰의 즐겨찾기 (T1)
let folder = null;             // { path, name, display, items } — 지금 저장할 곳 (T2, T3)
let fpct = 100;                // 글자 크기 % (E9, E11)
let newNames = new Set();      // 방금 저장한 파일 (오른쪽에 초록 테두리)

function localDate(d) { return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`; }
function dayLabel(d) {
  if (!d) return "날짜 모름";
  const t = new Date(d + "T00:00:00"), now = new Date();
  const today = localDate(now), yest = localDate(new Date(now.getTime() - 864e5));
  const base = `${t.getFullYear() !== now.getFullYear() ? t.getFullYear() + "년 " : ""}${t.getMonth() + 1}월 ${t.getDate()}일 (${WEEK[t.getDay()]})`;
  return d === today ? `오늘 · ${base}` : d === yest ? `어제 · ${base}` : base;
}

/* ================= 소식 (C# → 화면) ================= */
function onEvent(m) {
  switch (m.ev) {
    case "device": applySnapshot(m); break;
    case "items":
      for (const it of m.items) items.set(it.id, it);
      scheduleRender();
      break;
    case "scanDone":
      done = true; state = "ready";
      renderPhone(); renderBar();
      break;
    case "copyProgress": showCopyProgress(m); break;
    case "update": renderUpdate(m); break;
    case "win":                                   // E13: 큰 화면에서만 [창 크기] 버튼
      $("winMax").hidden = !m.resizable;
      $("winMax").textContent = m.max ? "\uE923" : "\uE922";   // Segoe 아이콘: 이전 크기 / 최대화
      $("winMax").title = m.max ? "창 작게 (이전 크기로)" : "창 크게 (화면 가득)";
      break;
  }
}

function applySnapshot(m) {
  const changed = (m.device?.id ?? null) !== (device?.id ?? null);
  state = m.state; device = m.device; done = m.done;
  if (changed) { items.clear(); selected.clear(); closeAllOverlays(); }
  for (const it of m.items || []) items.set(it.id, it);
  if (m.device || changed || !folder) {   // T11: 폰이 없어도 마지막 폰의 PC 쪽을 보여 준다
    favs = m.favs || [];
    folder = m.folder;
    fpct = m.fontPct || 100;
  }
  applyFont(false);
  $("phoneTitle").textContent = "📱 " + (device ? device.name : "폰");
  const owner = device ? device.name : m.owner;
  $("favOwner").textContent = owner ? `· ${owner}의 즐겨찾기` : "";
  renderAll();
}

/* ================= 왼쪽: 폰 (S1~S8) ================= */
let groupsCache = [];          // [{ label, ids }]
let visibleOrder = [];         // 화면 순서대로의 id

let kindF = "all";             // S9: all | photo | video
const passes = p => kindF === "all" || (kindF === "video") === !!p.video;
function sortedItems() {
  const s = $("sort").value, key = p => (p.date || "0000") + (p.time || "");
  return [...items.values()].filter(passes).sort((a, b) => s === "old" ? key(a).localeCompare(key(b)) || a.id - b.id
                                                        : key(b).localeCompare(key(a)) || b.id - a.id);
}
function buildGroups() {
  const s = $("sort").value, list = sortedItems(), out = [];
  if (s === "kind") {
    for (const k of KIND_ORDER) {
      const g = list.filter(p => p.kind === k);
      if (g.length) out.push({ label: KIND[k], ids: g.map(p => p.id) });
    }
  } else {
    for (const p of list) {
      const last = out[out.length - 1];
      if (last && last.key === p.date) last.ids.push(p.id);
      else out.push({ key: p.date, label: dayLabel(p.date), ids: [p.id] });
    }
  }
  return out;
}

function phoneTile(p) {
  const sel = selected.has(p.id);
  return `<div class="tile ${sel ? "sel" : ""}" data-id="${p.id}" draggable="true">
    <span class="ph">${p.video ? "🎬" : "🖼️"}</span>
    <img loading="lazy" decoding="async" src="/data/pthumb/${p.id}" alt="" onerror="this.remove()">
    ${p.kind !== "cam" && p.kind !== "etc" ? `<span class="badge">${KIND[p.kind]}</span>` : ""}
    ${p.video ? `<span class="play">▶</span>` : ""}
    <span class="check">${sel ? "✓" : ""}</span>
  </div>`;
}

function renderPhone() {
  const body = $("phoneBody");
  const nv = [...items.values()].filter(p => p.video).length;
  $("kindF").hidden = state === "none" || state === "locked";
  if (state === "none") {
    $("phoneCount").textContent = "";
    body.innerHTML = `<div class="nophone zoomable"><div class="cable">🔌</div>
      <h3>폰을 USB 선으로 연결해 주세요</h3><p>연결하면 폰 사진이 여기에 나타나요.</p></div>`;
    groupsCache = []; visibleOrder = [];
    return;
  }
  if (state === "locked") {
    $("phoneCount").textContent = "";
    body.innerHTML = `
      <div class="guide">
        <h3>폰 사진을 볼 수 없어요</h3>
        <p>폰에서 아래 두 가지를 해 주세요. 그러면 바로 사진이 나타나요.</p>
        <div class="steps">
          <div class="step"><div class="num">1</div>
            <div class="phone"><div class="clock">${new Date().toTimeString().slice(0, 5)}</div><div class="swipe">밀어서 잠금 해제</div></div>
            <div>폰 화면을 켜고<br><b>잠금을 풀어 주세요</b></div></div>
          <div class="step"><div class="num">2</div>
            <div class="phone" style="background:#3a4a5c"><div class="pop">
              <b>폰 데이터에 접근하도록 허용할까요?</b><br>연결된 기기에서 이 폰의 파일에 접근할 수 있게 됩니다.
              <div class="btns"><span>거부</span><span class="yes">허용</span></div></div></div>
            <div>창이 뜨면<br><b>"허용"을 눌러 주세요</b></div></div>
        </div>
      </div>`;
    groupsCache = []; visibleOrder = [];
    return;
  }
  $("phoneCount").textContent = "";
  renderKindF(nv);
  const scrollTop = body.scrollTop;
  groupsCache = buildGroups();
  visibleOrder = groupsCache.flatMap(g => g.ids);
  let html = !done
    ? `<div class="reading"><span class="spin"></span>폰 사진을 읽는 중이에요… 찾은 사진부터 보여드려요. (${items.size.toLocaleString()}장 찾음)</div>` : "";
  if (done && items.size === 0)
    html += `<div class="empty">폰에서 사진을 찾지 못했어요.</div>`;
  else if (done && !visibleOrder.length)
    html += `<div class="empty">${kindF === "video" ? "동영상이" : "사진이"} 없어요. 위에서 [전체]를 눌러 보세요.</div>`;
  groupsCache.forEach((g, gi) => {
    html += `<div class="group-head">${esc(g.label)}<span class="cnt">${g.ids.length}장</span>
      <span class="all" data-g="${gi}">${groupAllSelected(g) ? "이 묶음 모두 풀기" : "이 묶음 모두 고르기"}</span></div>
      <div class="grid">${g.ids.map(id => phoneTile(items.get(id))).join("")}</div>`;
  });
  body.innerHTML = html;
  body.scrollTop = scrollTop;
}
function renderKindF(nv) {
  const n = { all: items.size, photo: items.size - nv, video: nv };
  $("kindF").querySelectorAll("button").forEach(b => {
    const k = b.dataset.k, label = { all: "전체", photo: "사진", video: "동영상" }[k];
    b.classList.toggle("on", k === kindF);
    b.innerHTML = `${label}<span class="n">${n[k].toLocaleString()}</span>`;
  });
}
$("kindF").addEventListener("click", e => {
  const b = e.target.closest("button[data-k]"); if (!b || b.dataset.k === kindF) return;
  kindF = b.dataset.k;
  renderPhone(); $("phoneBody").scrollTop = 0; renderBar();
});
const groupAllSelected = g => g.ids.length > 0 && g.ids.every(id => selected.has(id));

let renderTimer = 0;
function scheduleRender() {                        // 읽는 중에는 0.4초에 한 번만 다시 그림
  if (renderTimer) return;
  renderTimer = setTimeout(() => { renderTimer = 0; renderPhone(); renderBar(); }, 400);
}

function updateTile(id) {                          // 고르기는 그 칸만 바꾼다 (사진이 많아도 빠르게)
  const t = $("phoneBody").querySelector(`.tile[data-id="${id}"]`);
  if (!t) return;
  const sel = selected.has(id);
  t.classList.toggle("sel", sel);
  t.querySelector(".check").textContent = sel ? "✓" : "";
}
function updateGroupLabels() {
  $("phoneBody").querySelectorAll(".all[data-g]").forEach(el => {
    const g = groupsCache[+el.dataset.g];
    if (g) el.textContent = groupAllSelected(g) ? "이 묶음 모두 풀기" : "이 묶음 모두 고르기";
  });
}
function toggle(id, on = !selected.has(id)) { on ? selected.add(id) : selected.delete(id); updateTile(id); }

/* S6, S7: 한 번 클릭 = 고르기, 빠르게 두 번 = 미리보기 (첫 클릭이 바꾼 선택은 되돌림) */
let lastClick = null;
$("phoneBody").addEventListener("click", e => {
  const all = e.target.closest(".all");
  if (all) {
    const g = groupsCache[+all.dataset.g];
    const on = !groupAllSelected(g);
    g.ids.forEach(id => toggle(id, on));
    updateGroupLabels(); renderBar(); return;
  }
  const t = e.target.closest(".tile"); if (!t) return;
  const id = +t.dataset.id, now = nowMs();
  if (lastClick && lastClick.id === id && now - lastClick.at < DBL_MS) {
    toggle(id, lastClick.before);
    lastClick = null; updateGroupLabels(); renderBar();
    openPreview("phone", visibleOrder.map(i => items.get(i)), visibleOrder.indexOf(id));
    return;
  }
  lastClick = { id, at: now, before: selected.has(id) };
  toggle(id);
  updateGroupLabels(); renderBar();
});
$("sort").onchange = () => { renderPhone(); };

/* ================= 오른쪽: PC (T1~T10) ================= */
function pcTile(p) {
  return `<div class="tile ${newNames.has(p.name) ? "new" : ""}" data-path="${esc(p.path)}">
    <span class="ph">${p.video ? "🎬" : "🖼️"}</span>
    <img loading="lazy" decoding="async" src="/data/fthumb?p=${encodeURIComponent(p.path)}" alt="" onerror="this.remove()">
    ${p.kind !== "cam" && p.kind !== "etc" ? `<span class="badge">${KIND[p.kind]}</span>` : ""}
    ${p.video ? `<span class="play">▶</span>` : ""}
  </div>`;
}

let favEdit = false;
function renderFavRow() {               // T7: 한 줄에 들어가는 만큼만. 지금 폴더는 항상 보이게
  const box = $("favs");
  if (!folder) { box.innerHTML = ""; return; }
  const isFav = favs.some(f => sameDir(f.path, folder.path));
  const chip = f => `<button class="fav ${sameDir(f.path, folder.path) ? "on" : ""} ${favs.some(x => sameDir(x.path, f.path)) ? "" : "once"}" data-f="${esc(f.path)}">📁 ${esc(f.name)}</button>`;
  for (let k = favs.length; k >= Math.min(1, favs.length); k--) {
    let shown = favs.slice(0, k);
    if (isFav && k > 0 && !shown.some(f => sameDir(f.path, folder.path))) shown[k - 1] = { path: folder.path, name: folder.name };
    if (!isFav) shown = [...shown, { path: folder.path, name: folder.name }];
    const hidden = favs.length - shown.filter(f => favs.some(x => sameDir(x.path, f.path))).length;
    box.innerHTML = shown.map(chip).join("")
      + (favs.length ? `<button class="fav more" id="openFavs">★ ${hidden ? `더 보기 (${hidden})` : "즐겨찾기 정리"}</button>` : "")
      + `<button class="fav other" id="openPicker">📂 다른 폴더…</button>`;
    const kids = [...box.children];
    if (kids.every(c => c.offsetTop === kids[0].offsetTop)) break;
  }
}

function renderPC() {
  renderFavRow();
  if (!folder) { $("path").innerHTML = ""; $("pcGrid").innerHTML = ""; return; }
  const isFav = favs.some(f => sameDir(f.path, folder.path));
  $("path").innerHTML = `<span>저장할 곳: <b>${esc(folder.display)}</b> · ${folder.items.length.toLocaleString()}장</span>`
    + (isFav || !device ? "" : `<button class="star" id="addStar">☆ 즐겨찾기에 추가</button>`);
  $("pcGrid").innerHTML = folder.items.length
    ? `<div class="grid" style="margin-top:14px">${folder.items.map(pcTile).join("")}</div>`
    : `<div class="empty">아직 이 폴더에 사진이 없어요.<br>왼쪽에서 고른 뒤 아래 [저장] 버튼을 누르세요.</div>`;
}

function renderBar() {
  const c = selected.size;
  const sz = [...selected].reduce((s, id) => s + (items.get(id)?.size || 0), 0);
  const hidden = [...selected].filter(id => items.has(id) && !passes(items.get(id))).length;
  $("selInfo").innerHTML = c ? `<b>${c.toLocaleString()}장</b> 골랐어요 (${mb(sz)})${hidden ? ` · 지금 안 보이는 ${hidden.toLocaleString()}장 포함` : ""}`
    : device && state !== "locked" ? "왼쪽에서 사진을 눌러 고르세요" : "";
  $("save").disabled = !c || !folder || !device || state === "locked";
  $("save").innerHTML = c && folder ? `고른 사진 ${c.toLocaleString()}장 → <u>${esc(folder.name)}</u>에 저장` : "고른 사진 → PC에 저장";
  $("clear").style.visibility = c ? "visible" : "hidden";
}
function renderAll() { renderPhone(); renderPC(); renderBar(); }

async function setFolder(path) {
  try {
    folder = await call("folder", { path });
    newNames = new Set();
    renderPC(); renderBar();
  } catch (err) { alert(err.message); }
}
const saveFavs = () => call("favs", { paths: favs.map(f => f.path) });

$("pcPane").addEventListener("click", e => {
  if (e.target.closest("#openPicker")) { openPicker(); return; }
  if (e.target.closest("#openFavs")) { openFavs(false); return; }
  if (e.target.closest("#addStar")) { favs.push({ path: folder.path, name: folder.name }); saveFavs(); renderPC(); return; }
  const f = e.target.closest(".fav[data-f]");
  if (f) { setFolder(f.dataset.f); return; }
});

/* T9: 컴퓨터 쪽 사진도 더블클릭하면 미리보기 (한 번 클릭은 아무 일 없음) */
let lastPcClick = null;
$("pcGrid").addEventListener("click", e => {
  const t = e.target.closest(".tile"); if (!t) return;
  const tiles = [...$("pcGrid").querySelectorAll(".tile")], idx = tiles.indexOf(t), now = nowMs();
  if (lastPcClick && lastPcClick.idx === idx && now - lastPcClick.at < DBL_MS) {
    lastPcClick = null; openPreview("pc", folder.items, idx); return;
  }
  lastPcClick = { idx, at: now };
});

/* T12: 컴퓨터 쪽 사진을 탐색기에서 선택된 채로 연다 (오른쪽 버튼 메뉴, 미리보기 버튼) */
const reveal = files => call("openFolder", { path: folder.path, files }).catch(err => alert(err.message));
let menuFile = null;
function closePcMenu() { $("pcMenu").classList.remove("show"); }
$("pcGrid").addEventListener("contextmenu", e => {
  const t = e.target.closest(".tile"); if (!t) return;
  e.preventDefault();
  menuFile = folder.items.find(p => p.path === t.dataset.path)?.name;
  if (!menuFile) return;
  const m = $("pcMenu"); m.classList.add("show");
  m.style.left = Math.max(0, Math.min(e.clientX, innerWidth - m.offsetWidth - 8)) + "px";
  m.style.top = Math.max(0, Math.min(e.clientY, innerHeight - m.offsetHeight - 8)) + "px";
});
$("pcMenuReveal").onclick = () => { closePcMenu(); reveal([menuFile]); };
document.addEventListener("pointerdown", e => { if (!e.target.closest("#pcMenu")) closePcMenu(); });
document.addEventListener("keydown", e => { if (e.key === "Escape") closePcMenu(); });
$("pcBody").addEventListener("scroll", closePcMenu);
window.addEventListener("blur", closePcMenu);

/* ================= 미리보기 (S7, T9) ================= */
let pv = { src: "phone", list: [], i: 0 };
function openPreview(src, list, i) {
  if (i < 0 || !list.length) return;
  pv = { src, list, i }; renderPreview(); $("preview").classList.add("show");
}
function renderPreview() {
  const p = pv.list[pv.i];
  const thumb = pv.src === "phone" ? `/data/pthumb/${p.id}` : `/data/fthumb?p=${encodeURIComponent(p.path)}`;
  const full = pv.src === "phone" ? `/data/pfull/${p.id}` : `/data/ffull?p=${encodeURIComponent(p.path)}`;
  $("pvImg").innerHTML = p.video
    ? `<img src="${thumb}" alt="" onerror="this.remove()"><button class="pv-play" id="pvPlay">▶ 동영상 재생</button>`
    : `<span class="ph">⏳</span><img src="${full}" alt="" style="position:absolute" onload="this.previousElementSibling?.remove()" onerror="this.src='${thumb}'">`;
  $("pvWhere").textContent = pv.src === "phone" ? `📱 ${device?.name ?? "폰"}` : `💻 ${folder.name} 폴더`;
  $("pvMeta").textContent = `${dayLabel(p.date)} ${p.time} · ${KIND[p.kind]} · ${mb(p.size)} · ${pv.i + 1} / ${pv.list.length}`
    + (p.video ? " · 동영상 플레이어로 재생돼요" : "");
  $("pvPick").style.display = pv.src === "phone" ? "" : "none";
  $("pvReveal").style.display = pv.src === "pc" ? "" : "none";
  const picked = selected.has(p.id);
  $("pvPick").textContent = picked ? "✓ 골랐어요 (누르면 취소)" : "이 사진 고르기";
  $("pvPick").classList.toggle("picked", picked);
  $("pvPrev").disabled = pv.i <= 0; $("pvNext").disabled = pv.i >= pv.list.length - 1;
}
$("pvImg").addEventListener("click", e => {
  if (!e.target.closest("#pvPlay")) return;
  const p = pv.list[pv.i];
  call("play", pv.src === "phone" ? { src: "phone", id: p.id } : { src: "pc", path: p.path }).catch(err => alert(err.message));
});
$("pvPick").onclick = () => { const id = pv.list[pv.i].id; toggle(id); updateGroupLabels(); renderPreview(); renderBar(); };
$("pvReveal").onclick = () => reveal([pv.list[pv.i].name]);
$("pvPrev").onclick = () => { if (pv.i > 0) { pv.i--; renderPreview(); } };
$("pvNext").onclick = () => { if (pv.i < pv.list.length - 1) { pv.i++; renderPreview(); } };
$("pvClose").onclick = () => $("preview").classList.remove("show");
document.addEventListener("keydown", e => {
  if (!$("preview").classList.contains("show")) return;
  if (e.key === "Escape") $("pvClose").click();
  if (e.key === "ArrowLeft") $("pvPrev").click();
  if (e.key === "ArrowRight") $("pvNext").click();
});

/* ================= 끌어다 놓기 (M3) ================= */
let dragIds = [];
$("phoneBody").addEventListener("dragstart", e => {
  const t = e.target.closest(".tile"); if (!t) return;
  const id = +t.dataset.id;
  dragIds = selected.has(id) ? [...selected] : [id];
  e.dataTransfer.setData("text/plain", dragIds.join(","));
  e.dataTransfer.effectAllowed = "copy";
  t.classList.add("dragging");
});
$("phoneBody").addEventListener("dragend", e => { e.target.classList?.remove("dragging"); });
const pcPane = $("pcPane");
pcPane.addEventListener("dragover", e => { if (!dragIds.length) return; e.preventDefault(); e.dataTransfer.dropEffect = "copy"; pcPane.classList.add("drop-over"); });
pcPane.addEventListener("dragleave", e => { if (!pcPane.contains(e.relatedTarget)) pcPane.classList.remove("drop-over"); });
pcPane.addEventListener("drop", e => {
  e.preventDefault(); pcPane.classList.remove("drop-over");
  if (dragIds.length && folder && device) doSave(dragIds);
  dragIds = [];
});

/* ================= 저장 (M1, M4, M5) ================= */
let saving = false;
async function doSave(ids) {
  if (saving || !ids.length) return;
  saving = true;
  let files = [];
  const dlg = $("saveDlg"), before = new Set(folder.items.map(p => p.name));
  $("saving").classList.add("show");
  dlg.innerHTML = `<h2>사진을 PC에 저장하는 중…</h2>
    <div class="big" id="prog">0 / ${ids.length}</div><div class="bar"><i id="bar"></i></div>
    <div style="color:var(--muted);font-size:17px">폰에 있는 사진은 그대로 남아요 (복사)</div>`;
  try {
    const r = await call("copy", { ids, dest: folder.path });
    ids.forEach(id => selected.delete(id));
    folder = r.folder; files = r.files;
    newNames = new Set(folder.items.map(p => p.name).filter(n => !before.has(n)));
    dlg.innerHTML = `<h2>${r.failed ? "⚠️ 일부를 저장하지 못했어요" : "✅ 다 됐어요"}</h2>
      <div class="big"><b>${r.saved}장</b>을 <b>${esc(folder.name)}</b>에 저장했어요.</div>
      ${r.skipped ? `<div class="skip">${r.skipped}장은 이미 있어서 건너뛰었어요.</div>` : ""}
      ${r.failed ? `<div class="fail">${r.failed}장은 저장하지 못했어요. 폰 연결을 확인해 주세요.</div>` : ""}
      <div class="row"><button class="pv-btn pick" id="okBtn">확인</button>
      <button class="pv-btn line" id="openBtn">폴더 열어 보기</button></div>`;
  } catch (err) {
    dlg.innerHTML = `<h2>⚠️ 저장하지 못했어요</h2><div class="fail">${esc(err.message)}</div>
      <div class="row"><button class="pv-btn pick" id="okBtn">확인</button></div>`;
  }
  saving = false;
  const close = () => { $("saving").classList.remove("show"); renderAll(); };
  $("okBtn").onclick = close;
  if ($("openBtn")) $("openBtn").onclick = () => { reveal(files); close(); };   // M6
  if (window.__onSaved) window.__onSaved();
}
function showCopyProgress(m) {
  if (!$("prog")) return;
  $("prog").textContent = `${Math.min(m.i + 1, m.n)} / ${m.n}`;
  $("bar").style.width = (m.i / m.n * 100) + "%";
}
$("save").onclick = () => doSave([...selected]);
$("clear").onclick = () => { [...selected].forEach(id => toggle(id, false)); updateGroupLabels(); renderBar(); };

/* ================= 즐겨찾기 모달 (T6, T7) ================= */
function openFavs(edit) { favEdit = edit; renderFavModal(); $("favOv").classList.add("show"); }
function renderFavModal() {
  $("favTitle").textContent = `★ ${device?.name ?? ""}의 즐겨찾기`;
  $("favHint").textContent = favEdit
    ? "◀ ▶ 로 순서를 바꾸고, ✕ 로 즐겨찾기에서 뺍니다. 앞쪽 폴더가 위 줄에 먼저 보여요. 폴더와 사진은 지워지지 않아요."
    : "저장할 폴더를 누르세요.";
  $("favList").innerHTML = favs.length ? favs.map((f, i) => favEdit
    ? `<div class="frow editrow"><button data-mv="${i}" data-d="-1" ${i === 0 ? "disabled" : ""} title="앞으로">◀</button>
        <span class="nm">📁 ${esc(f.name)}</span>
        <button data-mv="${i}" data-d="1" ${i === favs.length - 1 ? "disabled" : ""} title="뒤로">▶</button>
        <button class="rm" data-rm="${i}" title="즐겨찾기에서 빼기">✕</button></div>`
    : `<button class="frow ${sameDir(f.path, folder?.path) ? "cur" : ""}" data-pick="${esc(f.path)}">📁 ${esc(f.name)}<span class="n">${esc(f.path)}</span></button>`
  ).join("") : `<div class="empty" style="grid-column:1/-1">즐겨찾기가 없어요. [📂 다른 폴더…]에서 추가할 수 있어요.</div>`;
  $("favEditToggle").textContent = favEdit ? "✓ 다 했어요" : "✏️ 정리하기";
  $("favEditToggle").classList.toggle("done", favEdit);
  $("favEditToggle").style.visibility = favs.length && device ? "visible" : "hidden";
}
$("favList").addEventListener("click", e => {
  const pk = e.target.closest("[data-pick]");
  if (pk) { $("favOv").classList.remove("show"); setFolder(pk.dataset.pick); return; }
  const mv = e.target.closest("[data-mv]");
  if (mv) { const i = +mv.dataset.mv, j = i + +mv.dataset.d; [favs[i], favs[j]] = [favs[j], favs[i]]; saveFavs(); }
  const rm = e.target.closest("[data-rm]");
  if (rm) { favs.splice(+rm.dataset.rm, 1); if (!favs.length) favEdit = false; saveFavs(); }
  renderFavModal(); renderPC();
});
$("favEditToggle").onclick = () => { favEdit = !favEdit; renderFavModal(); };
$("favClose").onclick = () => { favEdit = false; $("favOv").classList.remove("show"); };
$("favOther").onclick = () => { $("favOv").classList.remove("show"); openPicker(); };

/* ================= 폴더 고르기 (T4, T5, T10) ================= */
let pk = { path: "", crumbs: [], kids: [] };
let addrEdit = false;

async function openPicker() {
  addrEdit = false; $("pkErr").textContent = ""; $("pkFav").checked = false; $("pkFav").parentElement.hidden = !device;   // T5: 기본 해제
  let start = "";
  if (folder) {
    const here = await call("dirs", { path: folder.path });
    start = here.crumbs.length > 1 ? here.crumbs[here.crumbs.length - 2].Path : "";
  }
  await loadPicker(start);
  $("pickerOv").classList.add("show");
}
async function loadPicker(path) {
  pk = await call("dirs", { path });
  addrEdit = false;
  renderPicker();
}
function renderPicker() {
  $("pkUp").disabled = !pk.path;
  renderAddr();
  $("pkList").innerHTML = pk.kids.map(k => {
    const info = [k.Folders ? `폴더 ${k.Folders}개` : "", k.Photos ? `사진 ${k.Photos}장` : ""].filter(Boolean).join(" · ");
    return `<button class="frow ${pk.path ? "" : "root"}" data-p="${esc(k.Path)}">${k.Icon} ${esc(k.Name)}<span class="n">${info}</span></button>`;
  }).join("") + (pk.path ? `<button class="frow mk" id="pkMk">＋ 여기에 새 폴더 만들기</button>` : "")
    + (pk.path && !pk.kids.length ? "" : "");
  const name = pk.crumbs.length ? pk.crumbs[pk.crumbs.length - 1].Name : "";
  $("pkOk").disabled = !pk.path;
  $("pkOk").textContent = pk.path ? `✓ "${name}"에 저장` : "폴더를 골라 주세요";
}
function renderAddr(errText = "") {
  const box = $("pkAddr");
  box.classList.toggle("editing", addrEdit); box.classList.toggle("bad", !!errText);
  $("pkErr").textContent = errText;
  if (addrEdit) {
    box.innerHTML = `<input id="pkInput" spellcheck="false" autocomplete="off" placeholder="폴더 경로를 붙여넣으세요 (예: D:\\옛날 사진\\2020)">
      <button class="go" id="pkGo">이동</button>`;
    const inp = $("pkInput"); inp.value = pk.path; inp.focus(); inp.select();
    return;
  }
  box.innerHTML = `<button class="seg ${pk.crumbs.length ? "" : "last"}" data-to="">💻 이 컴퓨터</button>`
    + pk.crumbs.map((c, i) => `<span class="sep">›</span><button class="seg ${i === pk.crumbs.length - 1 ? "last" : ""}" data-to="${esc(c.Path)}">${esc(c.Name)}</button>`).join("")
    + `<button class="edit" id="pkEdit" title="경로를 적거나 붙여넣어 이동 (Ctrl+V도 돼요)">✏️ 경로 입력</button>`;
  box.scrollLeft = box.scrollWidth;                // 길면 지금 위치(오른쪽 끝)가 보이게
  requestAnimationFrame(() => { box.scrollLeft = box.scrollWidth; });
}
async function goAddr(text) {
  const r = await call("resolve", { text });
  if (!r.path) {
    addrEdit = true; renderAddr(r.error || "");
    if (text) $("pkInput").value = text;
    return;
  }
  await loadPicker(r.path);
}
$("pkAddr").addEventListener("click", e => {
  const seg = e.target.closest(".seg");
  if (seg) { loadPicker(seg.dataset.to); return; }
  if (e.target.closest("#pkGo")) { goAddr($("pkInput").value); return; }
  if (!addrEdit && (e.target.closest("#pkEdit") || e.target === $("pkAddr"))) { addrEdit = true; renderAddr(); }
});
$("pkAddr").addEventListener("keydown", e => {
  if (e.target.id !== "pkInput") return;
  if (e.key === "Enter" && !e.isComposing) goAddr(e.target.value);
  if (e.key === "Escape") { e.stopPropagation(); addrEdit = false; renderAddr(); }
});
$("pkAddr").addEventListener("focusout", e => {
  if (addrEdit && !$("pkAddr").contains(e.relatedTarget))
    setTimeout(() => { if (addrEdit && document.activeElement?.id !== "pkInput") { addrEdit = false; renderAddr(); } }, 150);
});
document.addEventListener("paste", e => {          // 폴더 고르기 창에서는 Ctrl+V 만으로 이동
  if (!$("pickerOv").classList.contains("show") || $("nameOv").classList.contains("show")) return;
  if (e.target.id === "pkInput") return;
  e.preventDefault(); goAddr(e.clipboardData.getData("text"));
});
$("pkList").addEventListener("click", e => {
  if (e.target.closest("#pkMk")) { openNameDlg(); return; }
  const r = e.target.closest(".frow[data-p]");
  if (r) loadPicker(r.dataset.p);
});
$("pkUp").onclick = () => loadPicker(pk.crumbs.length > 1 ? pk.crumbs[pk.crumbs.length - 2].Path : "");
$("pkCancel").onclick = () => $("pickerOv").classList.remove("show");
$("pkOk").onclick = async () => {
  if (!pk.path) return;
  const name = pk.crumbs[pk.crumbs.length - 1].Name;
  if ($("pkFav").checked && !favs.some(f => sameDir(f.path, pk.path))) { favs.push({ path: pk.path, name }); saveFavs(); }
  $("pickerOv").classList.remove("show");
  await setFolder(pk.path);
};

/* ================= 새 폴더 (T8) ================= */
const RESERVED = /^(con|prn|aux|nul|com[1-9]|lpt[1-9])(\..*)?$/i;
function nameProblem(raw) {                       // 화면에서 바로 보여주는 검사 (C#도 같은 규칙으로 다시 검사)
  const name = raw.trim();
  if (!name) return { msg: "", ok: false };
  if (/[\\/:*?"<>|]/.test(name)) return { msg: '이름에 \\ / : * ? " < > | 는 쓸 수 없어요.', ok: false };
  if (/\.$/.test(name)) return { msg: "이름 끝에 점(.)은 쓸 수 없어요.", ok: false };
  if (RESERVED.test(name)) return { msg: "이 이름은 Windows에서 쓸 수 없어요. 다른 이름을 적어 주세요.", ok: false };
  if (name.length > 80) return { msg: "이름이 너무 길어요. 조금 줄여 주세요.", ok: false };
  if (pk.kids.some(k => k.Name.toLowerCase() === name.toLowerCase()))
    return { msg: `이미 "${name}" 폴더가 있어요. 다른 이름을 적어 주세요.`, ok: false };
  return { msg: "", ok: true };
}
function checkName() {
  const r = nameProblem($("nmInput").value);
  $("nmErr").textContent = r.msg;
  $("nmInput").classList.toggle("bad", !!r.msg);
  $("nmOk").disabled = !r.ok;
  return r.ok;
}
function openNameDlg(initial = "") {
  $("nmWhere").textContent = `📂 ${pk.crumbs.map(c => c.Name).join(" › ")} 안에 만들어요`;
  $("nmInput").value = initial; checkName();
  $("nameOv").classList.add("show"); $("nmInput").focus();
}
const closeNameDlg = () => $("nameOv").classList.remove("show");
$("nmInput").addEventListener("input", checkName);
$("nmInput").addEventListener("keydown", e => {
  if (e.key === "Enter" && !e.isComposing) $("nmOk").click();
  if (e.key === "Escape") closeNameDlg();
});
$("nmCancel").onclick = closeNameDlg;
$("nmOk").onclick = async () => {
  if (!checkName()) return;
  const r = await call("mkdir", { parent: pk.path, name: $("nmInput").value });
  if (!r.path) { $("nmErr").textContent = r.error; $("nmInput").classList.add("bad"); return; }
  closeNameDlg();
  await loadPicker(r.path);                       // 만든 폴더 안으로 바로 들어감
};

/* ================= 글자 크기 (E9, E11) ================= */
const F_MIN = 70, F_MAX = 180, F_STEP = 5, F_BTN = 10;
let fontSaveTimer = 0;
function applyFont(save = true) {
  fpct = Math.min(F_MAX, Math.max(F_MIN, Math.round(fpct / F_STEP) * F_STEP));
  document.documentElement.style.setProperty("--z", fpct / 100);
  $("fSlider").value = fpct;
  $("fSlider").style.setProperty("--fill", ((fpct - F_MIN) / (F_MAX - F_MIN) * 100) + "%");
  $("fLevel").textContent = fpct + "%";
  $("fMinus").disabled = fpct <= F_MIN; $("fPlus").disabled = fpct >= F_MAX;
  renderFavRow();
  if (save && device) { clearTimeout(fontSaveTimer); fontSaveTimer = setTimeout(() => call("setFont", { pct: fpct }), 300); }
}
$("fSlider").addEventListener("input", e => { fpct = +e.target.value; applyFont(); });
$("fMinus").onclick = () => { fpct -= F_BTN; applyFont(); };
$("fPlus").onclick = () => { fpct += F_BTN; applyFont(); };
$("fLevel").onclick = () => { fpct = 100; applyFont(); };
window.addEventListener("resize", () => renderFavRow());

/* ================= 설정 (E16) ================= */
function renderPrefs(p) {
  $("setAuto").checked = p.autoRun;
  $("setAsk").checked = p.ask;
  $("setAsk").disabled = p.autoRun;
  $("setAskRow").classList.toggle("off", p.autoRun);
  $("setAskNote").textContent = p.autoRun ? "자동 실행이 켜져 있어서 묻지 않아요." : "끄면 더 이상 묻지 않아요.";
  $("setVer").textContent = `버전 ${p.version}`;
}
async function openPrefs() {
  $("upCheck").textContent = "새 버전 확인";
  try { renderPrefs(await call("prefs")); $("setOv").classList.add("show"); } catch (err) { alert(err.message); }
}
async function savePrefs(change) {               // 실패하면 실제 값으로 되돌려 보여 준다
  try { renderPrefs(await call("setPrefs", change)); }
  catch (err) { alert(err.message); renderPrefs(await call("prefs")); }
}
const closePrefs = () => $("setOv").classList.remove("show");
$("setOpen").onclick = openPrefs;
$("setAuto").onchange = e => savePrefs({ autoRun: e.target.checked });
$("setAsk").onchange = e => savePrefs({ ask: e.target.checked });
$("setLog").onclick = () => call("openLog").catch(err => alert(err.message));
$("setClose").onclick = closePrefs;
document.addEventListener("keydown", e => { if (e.key === "Escape") closePrefs(); });

/* ================= 새 버전 (E17) ================= */
let up = { phase: "none" }, upSeen = "", upMax = 0;   // upMax: 받은 % 중 가장 큰 값. 줄어들면 다시 받는 중
const upShow = on => $("upOv").classList.toggle("show", on);
function renderUpdate(m) {
  up = m;
  upMax = m.phase === "download" ? Math.max(upMax, m.pct) : 0;
  $("upOpen").hidden = m.phase !== "available" && m.phase !== "error";
  if (m.phase === "none" || (m.phase === "available" && !["download", "test"].includes(upSeen))) { upSeen = m.phase; return; }
  if (m.phase === "available") { upSeen = m.phase; upShow(false); return; }    // 취소함
  drawUpdate(); upShow(true);
  upSeen = m.phase;
}
function drawUpdate() {
  const v = esc(up.version), row = b => `<div class="row">${b}</div>`;
  const btn = (id, text, kind = "pick") => `<button class="pv-btn ${kind}" id="${id}">${text}</button>`;
  $("upDlg").innerHTML = {
    available: `<h2>새 버전이 있어요</h2><p class="big">버전 ${v}(으)로 바꿀까요?</p>
      <p class="note">1~2분쯤 걸려요. 끝나면 저절로 다시 켜져요.<br>사진과 설정은 그대로 있어요.</p>` + row(btn("upNo", "나중에", "line") + btn("upGo", "지금 바꾸기")),
    download: `<h2>새 버전을 받고 있어요</h2><div class="bar"><i style="width:${upMax}%"></i></div><p class="note">${upMax < 99 ? up.pct + "%" : "거의 다 됐어요. 백신이 검사하느라 1~2분 걸릴 수 있어요."}</p>` + row(btn("upStop", "그만두기", "line")),
    test: `<h2>새 버전을 확인하고 있어요</h2><p class="note">1분 넘게 걸릴 수 있어요. 잠깐 기다려 주세요.</p>` + row(btn("upStop", "그만두기", "line")),
    error: `<h2>바꾸지 못했어요</h2><p class="fail">${esc(up.error)}</p>` + row(btn("upNo", "닫기", "line") + btn("upGo", "다시 해 보기")),
    done: `<h2>✓ 새 버전으로 바뀌었어요</h2><p class="big">버전 ${v}</p>` + row(btn("upNo", "확인")),
  }[up.phase] ?? "";
  if ($("upNo")) $("upNo").onclick = () => upShow(false);
  if ($("upGo")) $("upGo").onclick = () => call("updateInstall").catch(err => alert(err.message));
  if ($("upStop")) $("upStop").onclick = () => { $("upStop").disabled = true; call("updateCancel"); };
}
$("upOpen").onclick = () => { drawUpdate(); upShow(true); };
$("upCheck").onclick = async () => {
  const b = $("upCheck"); b.disabled = true; b.textContent = "확인하는 중…";
  try {
    const { found } = await call("updateCheck");
    b.textContent = found ? "새 버전 확인" : "✓ 최신 버전이에요";
    if (found) { closePrefs(); drawUpdate(); upShow(true); }
  } catch (err) { b.textContent = "새 버전 확인"; alert(err.message); }
  b.disabled = false;
};

/* ================= 창 ================= */
$("winMin").onclick = () => call("minimize");
$("winMax").onclick = () => call("maxToggle");
$("winClose").onclick = () => call("hide");
function closeAllOverlays() { document.querySelectorAll(".overlay.show").forEach(o => o.classList.remove("show")); }

/* ================= 시작 ================= */
(async () => {
  applySnapshot(await call("ready"));
  const scene = new URLSearchParams(location.search).get("scene");
  if (scene) runScene(scene);
})();

/* ================= 화면 확인용 장면 (--shot --scene) ================= */
const sleep = ms => new Promise(r => setTimeout(r, ms));
async function waitFor(cond, ms = 15000) { const t0 = nowMs(); while (!cond() && nowMs() - t0 < ms) await sleep(100); }
async function waitImages(ms = 6000) {
  const t0 = nowMs();
  while (nowMs() - t0 < ms) {
    const imgs = [...document.querySelectorAll("img")].filter(i => {
      const r = i.getBoundingClientRect();
      return r.bottom > 0 && r.top < innerHeight && r.width > 0;
    });
    if (imgs.every(i => i.complete)) break;
    await sleep(150);
  }
}
async function runScene(scene) {
  const steps = scene.split("+"), has = k => steps.includes(k);
  if (!has("reading") && !has("locked") && !has("none")) await waitFor(() => done);
  if (has("reading")) await waitFor(() => items.size > 0);
  if (has("big")) { fpct = 150; applyFont(false); }
  if (has("winbtn")) onEvent({ ev: "win", max: false, resizable: true });
  if (has("filter")) { toggle(visibleOrder[0], true); $("kindF").querySelector('[data-k="video"]').click(); }
  if (has("small")) { fpct = 70; applyFont(false); }
  if (has("picked") || has("preview")) visibleOrder.slice(0, 7).filter((_, i) => i % 2 === 0 || i === 1).forEach(id => toggle(id, true));
  if (has("saved")) [...visibleOrder.slice(0, 4), ...visibleOrder.slice(-3)].forEach(id => toggle(id, true));   // 새 사진 4 + 이미 옮긴 사진 3
  updateGroupLabels(); renderBar();
  if (has("preview")) openPreview("phone", visibleOrder.map(i => items.get(i)), 1);
  if (has("pcpreview")) openPreview("pc", folder.items, Math.min(2, folder.items.length - 1));
  if (has("pcmenu")) {                           // T12: 오른쪽 버튼 메뉴
    const t = $("pcGrid").querySelectorAll(".tile")[1], r = t.getBoundingClientRect();
    t.dispatchEvent(new MouseEvent("contextmenu", { bubbles: true, cancelable: true, clientX: r.left + 80, clientY: r.top + 80 }));
    if (has("reveal")) $("pcMenuReveal").click();
  }
  if (has("pcpreview") && has("reveal")) $("pvReveal").click();
  if (has("settings")) {                         // E16
    await openPrefs();
    if (has("toggle")) {                           // 켰다가 되돌리기: 화면 값이 실제 값과 함께 바뀌는지
      const before = await call("prefs"), seen = [];
      for (const id of ["setAuto", "setAuto", "setAsk", "setAsk"]) {
        if ($(id).disabled) { seen.push("off"); continue; }
        $(id).click(); await sleep(400);
        const p = await call("prefs"); seen.push($("setAuto").checked === p.autoRun && $("setAsk").checked === p.ask && JSON.stringify(p) !== JSON.stringify(seen.last ?? before));
        seen.last = p;
      }
      const ok = seen.every(x => x === true) && JSON.stringify(await call("prefs")) === JSON.stringify(before);
      $("setVer").textContent += ok ? "  [설정 테스트 통과]" : `  [설정 테스트 실패 ${seen}]`;
    }
  }
  if (has("latest")) $("upCheck").textContent = "✓ 최신 버전이에요";      // settings+latest: 가장 긴 글자
  if (has("update")) {
    await sleep(500);                              // 시작할 때 오는 실제 상태가 먼저 지나가게
    // E17: update+available / download / test / error / done
    renderUpdate({ phase: steps.find(s => ["download", "test", "error", "done"].includes(s)) ?? "available", version: "0.2.0", pct: 42, error: "받다가 끊겼어요. 인터넷 연결을 확인하고 다시 해 주세요." });
    if (up.phase === "available" && !has("button")) $("upOpen").click();
  }
  if (has("doupdate")) {                         // 업데이트 시험(--update-url): 실제 버튼을 누른다
    await waitFor(() => !$("upOpen").hidden, 30000);
    $("upOpen").click(); $("upGo").click();
    if (has("cancel")) { await waitFor(() => up.phase === "download" && up.pct > 0); $("upStop").click(); }
    return;
  }
  if (has("picker")) await openPicker();
  if (has("newfolder")) { await openPicker(); openNameDlg(pk.kids[0]?.Name ?? "새 폴더"); }
  if (has("mkdir")) { await openPicker(); openNameDlg("2026 설날"); await sleep(100); $("nmOk").click(); await waitFor(() => !$("nameOv").classList.contains("show"), 5000); await sleep(300); }
  if (has("addr")) { await openPicker(); addrEdit = true; renderAddr(); await goAddr("C:\\없는 폴더\\2018"); }
  if (has("clicks")) {                           // S6·S7: 실제 click 이벤트로 확인
    const tile = i => $("phoneBody").querySelectorAll(".tile")[i];
    tile(0).click();                               // 한 번 → 고름
    await sleep(DBL_MS + 100);
    tile(2).click(); await sleep(200); tile(2).click();   // 빠르게 두 번 → 미리보기, 2번은 안 골라짐
    const ok = selected.has(visibleOrder[0]) && !selected.has(visibleOrder[2]) && $("preview").classList.contains("show") && pv.i === 2;
    $("pvMeta").textContent += ok ? "  [클릭 테스트 통과]" : "  [클릭 테스트 실패]";
  }
  if (has("favs")) openFavs(false);
  if (has("favedit")) openFavs(true);
  if (has("saved")) { await new Promise(r => { window.__onSaved = r; doSave([...selected]); }); }
  if (has("saved") && has("reveal")) $("openBtn").click();
  if (has("saved") && has("closed")) $("okBtn").click();       // saved+closed: green border on new photos
  await sleep(has("reveal") ? 3000 : 300);
  await waitImages();
  call("shotReady");
}
