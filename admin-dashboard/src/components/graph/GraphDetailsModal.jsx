import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useGraphKit } from './GraphKitContext';
import GraphPopover from './GraphPopover';
import GraphIcon from './GraphIcon';
import {
  edgeConfidence,
  errorText,
  formatPeriod,
  formatUtc,
  isAliasKey,
  isClosed,
  isCurated,
  isStructuralEdge,
  isSystemNode,
  looksLikeId,
  nodeAliases,
  shortId,
  splitTags,
  tagValue,
  typeColor
} from './graphUtils';

function TypeChip({ type }) {
  return (
    <span className="gx-type-chip">
      <span className="gx-dot" style={{ background: typeColor(type) }} />
      {type}
    </span>
  );
}

function CopyId({ value }) {
  const { CopyId: KitCopyId } = useGraphKit();
  return <span className="gx-copy-id"><KitCopyId value={value} /></span>;
}

// A reserved tag value: ids get the fixed-width copyable treatment, everything else is plain text.
function TagValue({ value }) {
  return looksLikeId(value) ? <CopyId value={value} /> : value;
}

// A grid of label / value facts; rows with an empty value are left out.
function Facts({ rows }) {
  const shown = rows.filter((r) => r && r.value !== null && r.value !== undefined && r.value !== '');
  if (shown.length === 0) return null;
  return (
    <dl className="gx-facts">
      {shown.map((r) => (
        <div key={r.key} className={`gx-fact${r.wide ? ' gx-fact-wide' : ''}`}>
          <dt title={r.tip}>{r.label}</dt>
          <dd>{r.value}</dd>
        </div>
      ))}
    </dl>
  );
}

function Section({ title, tip, count, children }) {
  return (
    <section className="gx-msection">
      <h4 title={tip}>
        {title}
        {count !== undefined && <span className="gx-msection-count">{count}</span>}
      </h4>
      {children}
    </section>
  );
}

function TagList({ tags, omit = [] }) {
  const { t } = useTranslation();
  const { reserved, editable } = splitTags(tags);
  // alias.<normalized name> keys are left out: the node's Aliases fact shows the names.
  const shownReserved = reserved.filter((r) => !omit.includes(r.key.toLowerCase()) && !isAliasKey(r.key));
  return (
    <Section title={t('graph.tags')} count={editable.length}>
      {editable.length === 0 ? <p className="gx-hint">{t('graph.noTags')}</p> : (
        <ul className="gx-tag-chips">
          {editable.map((r) => <li key={r.key} className="gx-tag-chip"><span>{r.key}</span>{r.value}</li>)}
        </ul>
      )}
      {shownReserved.length > 0 && (
        <details className="gx-details">
          <summary title={t('graph.reservedTagsTip')}>{t('graph.reservedTagsCount', { count: shownReserved.length })}</summary>
          <dl className="gx-kv">
            {shownReserved.map((r) => (
              <div key={r.key} className="gx-kv-row"><dt>{r.key}</dt><dd><TagValue value={r.value} /></dd></div>
            ))}
          </dl>
        </details>
      )}
    </Section>
  );
}

// Sources and excerpts behind a node (GET /v1.0/graph/nodes/{id}/provenance).
function Provenance({ nodeId }) {
  const { t } = useTranslation();
  const { apiClient } = useGraphKit();
  const [state, setState] = useState({ loading: true, data: null, error: '' });

  useEffect(() => {
    let cancelled = false;
    setState({ loading: true, data: null, error: '' });
    apiClient.getGraphNodeProvenance(nodeId)
      .then((data) => { if (!cancelled) setState({ loading: false, data, error: '' }); })
      .catch((err) => { if (!cancelled) setState({ loading: false, data: null, error: errorText(err, t('graph.loadFailed')) }); });
    return () => { cancelled = true; };
  }, [apiClient, nodeId, t]);

  const sources = state.data?.sources || [];
  const excerpts = state.data?.excerpts || [];
  const sourceName = (id) => sources.find((s) => s.nodeId === id)?.name || shortId(id);

  return (
    <Section title={t('graph.provenance')} tip={t('graph.provenanceTip')} count={state.loading ? undefined : sources.length}>
      {state.loading && <p className="gx-hint">{t('graph.loading')}</p>}
      {state.error && <div className="gx-error">{state.error}</div>}
      {!state.loading && !state.error && sources.length === 0 && excerpts.length === 0 && (
        <p className="gx-hint">{state.data?.curated ? t('graph.provenanceCuratedOnly') : t('graph.provenanceNone')}</p>
      )}
      {sources.length > 0 && (
        <ul className="gx-source-list">
          {sources.map((s) => (
            <li key={s.nodeId || s.jobId}>
              {s.url ? (
                <a href={s.url} target="_blank" rel="noopener noreferrer" className="gx-source-link">{s.name || s.url}</a>
              ) : (
                <span className="gx-source-link">{s.name || shortId(s.nodeId)}</span>
              )}
              <div className="gx-source-meta">
                {s.jobId && <span>{t('graph.job')}: <code title={s.jobId}>{shortId(s.jobId, 18)}</code></span>}
                {s.linkId && <span>{t('graph.link')}: <code title={s.linkId}>{shortId(s.linkId, 18)}</code></span>}
                {s.sha256 && <span title={s.sha256}>SHA-256: <code>{s.sha256.slice(0, 12)}…</code></span>}
              </div>
            </li>
          ))}
        </ul>
      )}
      {excerpts.length > 0 && (
        <details className="gx-details" open={excerpts.length <= 3}>
          <summary>{t('graph.excerptsCount', { count: excerpts.length })}</summary>
          {excerpts.map((x, i) => (
            <blockquote key={`${x.nodeId}-${i}`} className="gx-excerpt">
              <p>{x.text}</p>
              <cite>{sourceName(x.sourceNodeId)}</cite>
            </blockquote>
          ))}
          <p className="gx-hint">{t('graph.excerptsHint')}</p>
        </details>
      )}
    </Section>
  );
}

function NodeLink({ id, name, type, onOpen }) {
  return (
    <button type="button" className="gx-node-link" onClick={() => onOpen({ kind: 'node', id })} title={name}>
      {type && <span className="gx-dot" style={{ background: typeColor(type) }} />}
      <span className="gx-node-link-name">{name}</span>
    </button>
  );
}

// The node's relationships on the canvas: each row opens the relationship or the node at its other end.
function Relationships({ node, edges, nodeOf, nodeName, onOpen }) {
  const { t } = useTranslation();
  const sorted = [...edges].sort((a, b) => {
    const da = a.fromNodeId === node.id ? 0 : 1;
    const db = b.fromNodeId === node.id ? 0 : 1;
    return da - db || String(a.edgeType).localeCompare(String(b.edgeType)) || nodeName(a.toNodeId).localeCompare(nodeName(b.toNodeId));
  });
  return (
    <Section title={t('graph.relationships')} tip={t('graph.relationshipsTip')} count={edges.length}>
      {edges.length === 0 && <p className="gx-hint">{t('graph.noLoadedEdges')}</p>}
      <ul className="gx-rel-list">
        {sorted.map((e) => {
          const outgoing = e.fromNodeId === node.id;
          const other = outgoing ? e.toNodeId : e.fromNodeId;
          const period = formatPeriod(e.tags, t);
          return (
            <li key={e.id} className={`gx-rel${isClosed(e.tags) ? ' gx-rel-closed' : ''}`}>
              <span className="gx-rel-dir" title={outgoing ? t('graph.outgoing') : t('graph.incoming')} aria-label={outgoing ? t('graph.outgoing') : t('graph.incoming')}>{outgoing ? '→' : '←'}</span>
              <button type="button" className="gx-rel-type" onClick={() => onOpen({ kind: 'edge', id: e.id })} title={t('graph.openRelationship')}>{e.edgeType}</button>
              <NodeLink id={other} name={nodeName(other)} type={nodeOf(other)?.nodeType} onOpen={onOpen} />
              <span className="gx-rel-meta">
                {period && <span className="gx-rel-period">{period}</span>}
                {isCurated(e) && <span className="gx-badge gx-badge-curated gx-badge-xs">{t('graph.curated')}</span>}
              </span>
            </li>
          );
        })}
      </ul>
    </Section>
  );
}

function ActionButton({ icon, label, onClick, className, disabled = false, title }) {
  return (
    <button type="button" className={className} onClick={onClick} disabled={disabled} title={title || label}>
      {icon && <GraphIcon name={icon} size={15} />}
      <span>{label}</span>
    </button>
  );
}

function MoreMenu({ items }) {
  const { t } = useTranslation();
  const { btn } = useGraphKit();
  return (
    <GraphPopover
      label={t('graph.moreActions')}
      role="menu"
      align="end"
      placement="above"
      panelClassName="gx-menu"
      renderTrigger={(props) => (
        <button {...props} className={`${btn.small} ${btn.secondary}`} title={t('graph.moreActions')} aria-label={t('graph.moreActions')}>
          <GraphIcon name="more" size={15} />
        </button>
      )}
    >
      {(close) => items.map((it) => (
        <button key={it.key} type="button" role="menuitem" className="gx-menu-item" onClick={() => { close(); it.onClick(); }}>
          <GraphIcon name={it.icon} size={15} />
          <span>{it.label}</span>
        </button>
      ))}
    </GraphPopover>
  );
}

/**
 * Details of the node or relationship the user opened from the canvas, as a modal: a header (type, name,
 * badges, back), key facts, sections (content, relationships, tags, provenance for a node; ends, confidence,
 * and valid period for a relationship), and one action bar: destructive on the left, the rest on the right with
 * Edit as the primary action. Opening a relationship or a neighbor from the lists replaces the content;
 * Back returns. Edit actions are left out for system nodes and structural relationships.
 */
function GraphDetailsModal({
  entry,
  canGoBack,
  node,
  edge,
  edgesOf,
  edgeOf,
  nodeOf,
  nodeName,
  expanded,
  collapseCount,
  expanding,
  onOpen,
  onBack,
  onClose,
  onExpand,
  onCollapse,
  onEditNode,
  onDeleteNode,
  onMergeNode,
  onNewEdge,
  onEditEdge,
  onDeleteEdge,
  onPathFrom,
  onPathTo,
  onHistory,
  onCenter,
  onRemoveFromCanvas,
  onRemoveEdgeFromCanvas
}) {
  const { t } = useTranslation();
  const { Modal, btn } = useGraphKit();
  const small = `${btn.small} `;

  const backButton = canGoBack ? (
    <button type="button" className="gx-icon-btn gx-back-btn" onClick={onBack} title={t('graph.back')} aria-label={t('graph.back')}>
      <GraphIcon name="back" />
    </button>
  ) : null;

  if (entry.kind === 'edge' && edge) {
    const e = edge;
    const structural = isStructuralEdge(e);
    const conf = edgeConfidence(e);
    const validFrom = tagValue(e.tags, 'validFrom');
    const validTo = tagValue(e.tags, 'validTo');
    const observed = tagValue(e.tags, 'observedUtc');
    const supersededBy = tagValue(e.tags, 'supersededBy');
    const successor = supersededBy ? edgeOf(supersededBy) : null;
    const period = formatPeriod(e.tags, t);
    const title = (
      <span className="gx-mtitle">
        {backButton}
        <span className="gx-mtitle-text">
          <span className="gx-mkicker">{t('graph.relationship')}</span>
          <span className="gx-mname">{e.edgeType}</span>
        </span>
        <span className="gx-mbadges">
          {isCurated(e) && <span className="gx-badge gx-badge-curated" title={t('graph.curatedTip')}>{t('graph.curated')}</span>}
          {isClosed(e.tags) && <span className="gx-badge" title={t('graph.closedTip')}>{t('graph.closed')}</span>}
          {structural && <span className="gx-badge" title={t('graph.structuralEdgeError')}>{t('graph.readOnly')}</span>}
        </span>
      </span>
    );
    const footer = (
      <div className="gx-actionbar">
        <div className="gx-actionbar-start">
          {!structural && <ActionButton key={`${entry.kind}-trash`} icon="trash" label={t('graph.delete')} className={small + btn.danger} onClick={() => onDeleteEdge(e)} />}
        </div>
        <div className="gx-actionbar-end">
          <ActionButton key={`${entry.kind}-history`} icon="history" label={t('graph.history')} className={small + btn.secondary} onClick={() => onHistory(e.id)} title={t('graph.historyTip')} />
          <ActionButton key={`${entry.kind}-target`} icon="target" label={t('graph.centerOnCanvas')} className={small + btn.secondary} onClick={() => onCenter({ kind: 'edge', id: e.id })} />
          <ActionButton key={`${entry.kind}-hide`} icon="eyeOff" label={t('graph.removeFromCanvas')} className={small + btn.secondary} onClick={() => onRemoveEdgeFromCanvas(e.id)} title={t('graph.removeFromCanvasTip')} />
          {!structural && <ActionButton key={`${entry.kind}-edit`} icon="edit" label={t('graph.edit')} className={small + btn.primary} onClick={() => onEditEdge(e)} />}
        </div>
      </div>
    );
    return (
      <Modal title={title} ariaLabel={`${t('graph.relationship')}: ${e.edgeType}`} size="full" onClose={onClose} footer={footer}>
        <div className="gx-root gx-mbody">
          <div className="gx-ends">
            <NodeLink id={e.fromNodeId} name={nodeName(e.fromNodeId)} type={nodeOf(e.fromNodeId)?.nodeType} onOpen={onOpen} />
            <span className={`gx-ends-arrow${isClosed(e.tags) ? ' gx-ends-arrow-closed' : ''}`}>
              <span>{e.edgeType}</span>
            </span>
            <NodeLink id={e.toNodeId} name={nodeName(e.toNodeId)} type={nodeOf(e.toNodeId)?.nodeType} onOpen={onOpen} />
          </div>
          <Facts rows={[
            {
              key: 'conf',
              label: t('graph.confidence'),
              tip: t('graph.confidenceTip'),
              value: conf === null ? '—' : (
                <span className="gx-meter" title={conf.toFixed(2)}>
                  <span className="gx-meter-bar"><span style={{ width: `${Math.max(0, Math.min(1, conf)) * 100}%` }} /></span>
                  {conf.toFixed(2)}
                </span>
              )
            },
            { key: 'period', label: t('graph.validPeriod'), value: period || t('graph.undated') },
            { key: 'from', label: t('graph.validFrom'), tip: t('graph.validFromTip'), value: validFrom },
            { key: 'to', label: t('graph.validTo'), tip: t('graph.validToTip'), value: validTo },
            { key: 'observed', label: t('graph.observed'), tip: t('graph.observedTip'), value: observed ? formatUtc(observed) : '' },
            {
              key: 'superseded',
              label: t('graph.supersededBy'),
              tip: t('graph.supersededByTip'),
              wide: true,
              value: supersededBy ? (successor ? (
                <button type="button" className="gx-link-btn" onClick={() => onOpen({ kind: 'edge', id: successor.id })} title={successor.id}>
                  {`${successor.edgeType} → ${nodeName(successor.toNodeId)}`}
                  {formatPeriod(successor.tags, t) ? ` (${formatPeriod(successor.tags, t)})` : ''}
                </button>
              ) : (
                <span><code>{supersededBy}</code><span className="gx-muted"> · {t('graph.supersededNotLoaded')}</span></span>
              )) : ''
            },
            { key: 'id', label: t('graph.id'), wide: true, value: <CopyId value={e.id} /> }
          ]} />
          <TagList tags={e.tags} omit={['validfrom', 'validto', 'observedutc', 'supersededby', 'confidence']} />
        </div>
      </Modal>
    );
  }

  const n = node;
  if (!n) return null;
  const system = isSystemNode(n);
  const edges = edgesOf(n.id);
  const title = (
    <span className="gx-mtitle">
      {backButton}
      <span className="gx-mtitle-text">
        <span className="gx-mkicker"><TypeChip type={n.nodeType} /></span>
        <span className="gx-mname">{n.name || n.canonicalName || n.id}</span>
      </span>
      <span className="gx-mbadges">
        {isCurated(n) && <span className="gx-badge gx-badge-curated" title={t('graph.curatedTip')}>{t('graph.curated')}</span>}
        {system && <span className="gx-badge" title={t('graph.systemNodeReadOnly')}>{t('graph.systemNode')}</span>}
        {expanded && <span className="gx-badge gx-badge-expanded" title={t('graph.expandedTip')}>{t('graph.expanded')}</span>}
      </span>
    </span>
  );
  const moreItems = [
    { key: 'center', icon: 'target', label: t('graph.centerOnCanvas'), onClick: () => onCenter({ kind: 'node', id: n.id }) },
    { key: 'from', icon: 'path', label: t('graph.pathFromHere'), onClick: () => onPathFrom(n) },
    { key: 'to', icon: 'path', label: t('graph.pathToHere'), onClick: () => onPathTo(n) }
  ];
  if (!system && onMergeNode) {
    moreItems.push({ key: 'merge', icon: 'merge', label: t('graph.mergeInto'), onClick: () => onMergeNode(n) });
  }
  const aliases = nodeAliases(n);
  const footer = (
    <div className="gx-actionbar">
      <div className="gx-actionbar-start">
        {!system && <ActionButton key={`${entry.kind}-trash`} icon="trash" label={t('graph.delete')} className={small + btn.danger} onClick={() => onDeleteNode(n)} />}
      </div>
      <div className="gx-actionbar-end">
        {expanded ? (
          <ActionButton
            key={`${entry.kind}-collapse`}
            icon="collapse"
            label={t('graph.collapse')}
            className={small + btn.secondary}
            onClick={() => onCollapse(n.id)}
            title={t('graph.collapseTip', { count: collapseCount })}
          />
        ) : (
          <ActionButton
            key={`${entry.kind}-expand`}
            icon="expand"
            label={expanding ? t('graph.loading') : t('graph.expand')}
            className={small + btn.secondary}
            onClick={() => onExpand(n.id)}
            disabled={expanding}
            title={t('graph.expandTip')}
          />
        )}
        {!system && <ActionButton key={`${entry.kind}-link`} icon="link" label={t('graph.addRelationship')} className={small + btn.secondary} onClick={() => onNewEdge(n)} />}
        <ActionButton key={`${entry.kind}-history`} icon="history" label={t('graph.history')} className={small + btn.secondary} onClick={() => onHistory(n.id)} title={t('graph.historyTip')} />
        <ActionButton key={`${entry.kind}-hide`} icon="eyeOff" label={t('graph.removeFromCanvas')} className={small + btn.secondary} onClick={() => onRemoveFromCanvas(n.id)} title={t('graph.removeFromCanvasTip')} />
        <MoreMenu items={moreItems} />
        {!system && <ActionButton key={`${entry.kind}-edit`} icon="edit" label={t('graph.edit')} className={small + btn.primary} onClick={() => onEditNode(n)} />}
      </div>
    </div>
  );

  return (
    <Modal title={title} ariaLabel={`${n.nodeType}: ${n.name || n.id}`} size="full" onClose={onClose} footer={footer}>
      <div className="gx-root gx-mbody">
        <Facts rows={[
          { key: 'type', label: t('graph.nodeType'), value: n.nodeType },
          { key: 'canonical', label: t('graph.canonicalName'), tip: t('graph.canonicalNameTip'), value: n.canonicalName || '—' },
          {
            key: 'labels',
            label: t('graph.labels'),
            value: (n.labels || []).length ? (n.labels || []).map((l) => <span key={l} className="gx-label-chip">{l}</span>) : '—'
          },
          {
            key: 'aliases',
            label: t('graph.aliases'),
            tip: t('graph.aliasesTip'),
            wide: true,
            value: aliases.length ? aliases.map((a) => <span key={a} className="gx-label-chip">{a}</span>) : ''
          },
          { key: 'id', label: t('graph.id'), wide: true, value: <CopyId value={n.id} /> }
        ]} />
        {n.content && (
          <Section title={t('graph.content')}>
            <div className="gx-content">{n.content}</div>
          </Section>
        )}
        <Relationships node={n} edges={edges} nodeOf={nodeOf} nodeName={nodeName} onOpen={onOpen} />
        <TagList tags={n.tags} />
        <Provenance nodeId={n.id} />
      </div>
    </Modal>
  );
}

export default GraphDetailsModal;
