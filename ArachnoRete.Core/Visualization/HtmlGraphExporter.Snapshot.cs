//-----------------------------------------------------------------------
// <copyright file="HtmlGraphExporter.Snapshot.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArachnoRete.Core.Visualization
{
    /// <summary>
    /// This class is a partial implementation of <see cref="HtmlGraphExporter"/> that provides functionality for exporting 
    /// snapshots of the network graph.
    /// </summary>
    public sealed partial class HtmlGraphExporter
    {
        /// <summary>
        /// Options for JSON serialization of snapshots, including camelCase property naming, relaxed escaping, and enum conversion to strings.
        /// </summary>
        private static readonly JsonSerializerOptions SnapshotSerializerOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() }
        };

        /// <summary>
        /// Exports a snapshot as the same interactive graph page plus a side panel: the recorded events (filterable;
        /// selecting one highlights its correlation path in the graph and lists the steps, with ENTRY / EXIT / WITHDRAWN
        /// markers) and, when a node is clicked, the items it held at capture time with expandable contents.
        /// </summary>
        /// <param name="snapshot">The snapshot to render.</param>
        /// <returns>A self-contained HTML document.</returns>
        public string Export(NetworkSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            return Render(snapshot.Graph, snapshot);
        }

        /// <summary>
        /// Gets the CSS for the snapshot side panel and its contents. This is a separate method so it can be used in the unit tests.
        /// </summary>
        /// <returns>The CSS code as a string.</returns>
        private static string SnapshotCss() => SnapshotStyle;

        /// <summary>
        /// Gets the JavaScript for the snapshot side panel and its contents. This is a separate method so it can be used in the unit tests.
        /// </summary>
        /// <param name="snapshot">The snapshot to render.</param>
        /// <returns>The JavaScript code as a string.</returns>
        private static string SnapshotScript(NetworkSnapshot snapshot)
        {
            var data = new { capturedAt = snapshot.CapturedAt, events = snapshot.Events, items = snapshot.NodeItems };
            // Keep '<' out of the embedded JSON so values such as "</script>" cannot end the script block.
            string json = JsonSerializer.Serialize(data, SnapshotSerializerOptions).Replace("<", "\\u003c");
            return SnapshotScriptTemplate.Replace("__DATA__", json);
        }

        /// <summary>
        /// The CSS for the snapshot side panel and its contents. This is a separate constant so it can be used in the unit tests.
        /// </summary>
        private const string SnapshotStyle = """
    #network { width: calc(100% - 380px); }
    #side { position: fixed; right: 0; top: 46px; bottom: 0; width: 380px; overflow: auto; background: #ffffff; border-left: 1px solid #cccccc; font-size: 12px; }
    #side h2 { font-size: 13px; margin: 0; padding: 8px 10px; background: #eeeeee; }
    #side .box { padding: 6px 10px; }
    #side input { width: 95%; margin: 4px 0; }
    #side .ev { padding: 2px 4px; cursor: pointer; border-bottom: 1px solid #eeeeee; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    #side .ev:hover { background: #eef5ff; }
    #side .ev.sel { background: #ffe9a8; white-space: normal; word-break: break-word; }
    #side .sum, #side summary, #side li { white-space: normal; word-break: break-word; }
    #side .sum { white-space: pre-wrap; margin: 4px 0; }
    #side .tag { font-size: 10px; padding: 0 3px; margin-left: 3px; border-radius: 2px; color: #ffffff; }
    #side .ENTRY { background: #2e8b57; } #side .EXIT { background: #b22222; } #side .WITHDRAWN { background: #cc7a00; }
    #side ul { margin: 2px 0 2px 14px; padding: 0; list-style: none; }
    #side details { margin: 2px 0; }
    #side .muted { color: #777777; }
""";

        /// <summary>
        /// The JavaScript for the snapshot side panel and its contents. This is a separate constant so it can be used in the unit tests.
        /// </summary>
        private const string SnapshotScriptTemplate = """
    (function () {
      const snap = __DATA__;
      const side = document.getElementById('side');
      const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text !== undefined) e.textContent = text; return e; };
      const short = id => (id || '').substring(0, 8);
      const nodeLabel = id => { const n = id ? nodes.get(id) : null; return n ? n.label.split('\n')[0] + ' (' + id + ')' : (id || '(no node)'); };
      const flags = ev => { const f = []; if (ev.isEntry) f.push('ENTRY'); if (ev.isExit) f.push('EXIT'); if (ev.isMatchWithdrawn) f.push('WITHDRAWN'); return f; };
      const byCorr = {};
      snap.events.forEach(ev => { (byCorr[ev.correlationId] = byCorr[ev.correlationId] || []).push(ev); });

      side.appendChild(el('h2', null, 'Snapshot taken ' + snap.capturedAt));
      const detail = el('div', 'box');
      side.appendChild(detail);
      side.appendChild(el('h2', null, 'Events (' + snap.events.length + ', newest first)'));
      const filterBox = el('div', 'box');
      const filter = document.createElement('input');
      filter.placeholder = 'filter by kind, node or text';
      filterBox.appendChild(filter);
      side.appendChild(filterBox);
      const list = el('div');
      side.appendChild(list);

      function renderTree(d) {
        const li = el('li');
        li.textContent = d.value !== null && d.value !== undefined ? d.name + ': ' + d.value : d.name;
        if (d.children && d.children.length) {
          const ul = el('ul');
          d.children.forEach(c => ul.appendChild(renderTree(c)));
          li.appendChild(ul);
        }
        return li;
      }

      function showNode(id) {
        highlight([], null);
        detail.textContent = '';
        detail.appendChild(el('b', null, nodeLabel(id)));
        const entry = snap.items[id];
        if (!entry) { detail.appendChild(el('div', 'muted', 'This node holds no copied items.')); return; }
        detail.appendChild(el('div', 'muted', entry.items.length + ' of ' + entry.totalCount + ' item(s) copied' + (entry.isTruncated ? ' (truncated)' : '')));
        entry.items.forEach(item => {
          const d = document.createElement('details');
          d.appendChild(el('summary', null, item.summary));
          const ul = el('ul');
          ul.appendChild(renderTree(item.detail));
          d.appendChild(ul);
          detail.appendChild(d);
        });
      }

      const base = {};
      function highlight(pathIds, eventNodeId) {
        Object.keys(base).forEach(id => nodes.update({ id: id, color: base[id].color, borderWidth: base[id].borderWidth }));
        Object.keys(base).forEach(k => delete base[k]);
        const mark = (id, border, width) => {
          const n = nodes.get(id);
          if (!n) return;
          if (!base[id]) base[id] = { color: n.color, borderWidth: n.borderWidth || 1 };
          const bg = typeof n.color === 'string' ? n.color : ((n.color && n.color.background) || '#add8e6');
          const c = { background: bg, border: border };
          nodes.update({ id: id, color: { background: bg, border: border, highlight: c, hover: c }, borderWidth: width, borderWidthSelected: width });
        };
        pathIds.forEach(id => mark(id, '#ff9900', 3));
        if (eventNodeId) mark(eventNodeId, '#d62728', 6);
      }

      function showEvent(ev, row) {
        document.querySelectorAll('#side .ev.sel').forEach(r => r.classList.remove('sel'));
        row.classList.add('sel');
        const path = (byCorr[ev.correlationId] || []).slice().sort((a, b) => a.sequence - b.sequence);
        const ids = Array.from(new Set(path.map(p => p.nodeId).filter(x => x)));
        highlight(ids, ev.nodeId);
        network.selectNodes(ids, false);
        if (ev.nodeId) network.focus(ev.nodeId, { scale: 1, animation: true });
        detail.textContent = '';
        detail.appendChild(el('b', null, '#' + ev.sequence + ' ' + ev.kind + ' at ' + nodeLabel(ev.nodeId)));
        detail.appendChild(el('div', 'sum', ev.summary));
        if (ev.causedBy && ev.causedBy !== '00000000-0000-0000-0000-000000000000') {
          detail.appendChild(el('div', 'muted', 'Caused by ' + short(ev.causedBy) + ' (' + (byCorr[ev.causedBy] || []).length + ' event(s) in this snapshot)'));
        }
        const caused = snap.events.filter(e => e.causedBy === ev.correlationId).length;
        if (caused) detail.appendChild(el('div', 'muted', 'This fact caused ' + caused + ' event(s) on other items.'));
        detail.appendChild(el('div', 'muted', 'Path ' + short(ev.correlationId) + ' (' + path.length + ' step(s)):'));
        path.forEach(p => {
          const line = el('div', null, '#' + p.sequence + ' ' + p.kind + ' ' + nodeLabel(p.nodeId));
          flags(p).forEach(f => line.appendChild(el('span', 'tag ' + f, f)));
          detail.appendChild(line);
        });
      }

      function renderList() {
        const q = filter.value.toLowerCase();
        list.textContent = '';
        snap.events.slice().reverse().forEach(ev => {
          const text = '#' + ev.sequence + ' ' + ev.kind + ' ' + (ev.nodeId || '') + ' ' + ev.summary;
          if (q && text.toLowerCase().indexOf(q) < 0) return;
          const row = el('div', 'ev', text);
          flags(ev).forEach(f => row.appendChild(el('span', 'tag ' + f, f)));
          row.title = text;
          row.addEventListener('click', () => showEvent(ev, row));
          list.appendChild(row);
        });
      }

      filter.addEventListener('input', renderList);
      network.on('selectNode', params => { if (params.nodes.length === 1) showNode(params.nodes[0]); });
      renderList();
    })();
""";
    }
}
