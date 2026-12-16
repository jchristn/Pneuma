import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useGraphKit } from './GraphKitContext';
import { enumeration, errorText, isSystemNode, typeColor } from './graphUtils';

const LIMIT = 8;

/**
 * Pick a node of the subject by name (for a relationship's other end). Lists the canvas's nodes first while the
 * query is empty, then the subject's matches. System nodes are left out: relationships to them are structural.
 */
function GraphNodePicker({ id, subjectId, canvasNodes = [], excludeId = null, onPick }) {
  const { t } = useTranslation();
  const { apiClient } = useGraphKit();
  const [q, setQ] = useState('');
  const [query, setQuery] = useState('');
  const [results, setResults] = useState([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');

  useEffect(() => {
    const timer = setTimeout(() => setQuery(q.trim()), 250);
    return () => clearTimeout(timer);
  }, [q]);

  useEffect(() => {
    if (!query || !subjectId) return undefined;
    let cancelled = false;
    setLoading(true);
    setError('');
    apiClient.listGraphNodes(subjectId, { q: query, skip: 0, maxResults: LIMIT, includeSystem: false })
      .then((resp) => { if (!cancelled) setResults(enumeration(resp).items); })
      .catch((err) => { if (!cancelled) { setResults([]); setError(errorText(err, t('graph.loadFailed'))); } })
      .finally(() => { if (!cancelled) setLoading(false); });
    return () => { cancelled = true; };
  }, [apiClient, subjectId, query, t]);

  const shown = (query ? results : canvasNodes.slice(0, LIMIT))
    .filter((n) => n && n.id !== excludeId && !isSystemNode(n));

  return (
    <div className="gx-picker">
      <input
        id={id}
        type="search"
        value={q}
        onChange={(e) => setQ(e.target.value)}
        placeholder={t('graph.pickNodePlaceholder')}
        autoComplete="off"
      />
      {error && <div className="gx-field-error">{error}</div>}
      <ul className="gx-picker-list" aria-label={query ? t('graph.search') : t('graph.onCanvas')}>
        {shown.map((n) => (
          <li key={n.id}>
            <button type="button" className="gx-result" onClick={() => onPick(n)}>
              <span className="gx-dot" style={{ background: typeColor(n.nodeType) }} />
              <span className="gx-result-name">{n.name || n.canonicalName || n.id}</span>
              <span className="gx-result-type">{n.nodeType}</span>
            </button>
          </li>
        ))}
      </ul>
      {loading && <div className="gx-hint">{t('graph.loading')}</div>}
      {!loading && query && shown.length === 0 && !error && <div className="gx-hint">{t('graph.noMatches')}</div>}
    </div>
  );
}

export default GraphNodePicker;
