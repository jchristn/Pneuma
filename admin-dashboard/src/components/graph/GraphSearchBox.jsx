import { useCallback, useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useGraphKit } from './GraphKitContext';
import GraphIcon from './GraphIcon';
import { enumeration, errorText, typeColor } from './graphUtils';

const PAGE = 25;

/**
 * The toolbar search: a field that drops down the subject's matching nodes (GET
 * /v1.0/subjects/{id}/graph/nodes), filterable by type, paged with "Load more". Choosing a result adds it to the
 * canvas (or, when it is already there, selects it); "Add all" adds the loaded page. An empty query lists
 * nodes, so focusing the field is also a way to browse.
 */
function GraphSearchBox({ subjectId, nodeTypes, includeSystem, loadedIds, onAddNode, onAddNodes, onFocusNode }) {
  const { t } = useTranslation();
  const { apiClient } = useGraphKit();
  const [q, setQ] = useState('');
  const [query, setQuery] = useState('');
  const [type, setType] = useState('');
  const [results, setResults] = useState([]);
  const [total, setTotal] = useState(0);
  const [end, setEnd] = useState(true);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');
  const [open, setOpen] = useState(false);
  const rootRef = useRef(null);
  const listRef = useRef(null);
  const inputRef = useRef(null);
  const listId = useId();

  useEffect(() => {
    const timer = setTimeout(() => setQuery(q.trim()), 300);
    return () => clearTimeout(timer);
  }, [q]);

  const search = useCallback(async (skip) => {
    if (!subjectId) return;
    setLoading(true);
    setError('');
    try {
      const resp = await apiClient.listGraphNodes(subjectId, { q: query, type, skip, maxResults: PAGE, includeSystem });
      const page = enumeration(resp);
      setResults((prev) => (skip === 0 ? page.items : [...prev, ...page.items]));
      setTotal(page.total);
      setEnd(page.end);
    } catch (err) {
      setError(errorText(err, t('graph.loadFailed')));
      if (skip === 0) setResults([]);
    } finally {
      setLoading(false);
    }
  }, [apiClient, subjectId, query, type, includeSystem, t]);

  useEffect(() => { search(0); }, [search]);

  useEffect(() => {
    if (!open) return undefined;
    const onPointer = (e) => {
      if (rootRef.current && !rootRef.current.contains(e.target)) setOpen(false);
    };
    document.addEventListener('pointerdown', onPointer, true);
    return () => document.removeEventListener('pointerdown', onPointer, true);
  }, [open]);

  const items = () => [...(listRef.current?.querySelectorAll('.gx-result') || [])];

  const onInputKeyDown = (e) => {
    if (e.key === 'ArrowDown') {
      setOpen(true);
      setTimeout(() => items()[0]?.focus(), 0);
      e.preventDefault();
    } else if (e.key === 'Escape') {
      if (open) { setOpen(false); e.stopPropagation(); } else setQ('');
    } else if (e.key === 'Enter' && results.length > 0) {
      choose(results[0]);
      e.preventDefault();
    }
  };

  const onListKeyDown = (e) => {
    const list = items();
    const at = list.indexOf(document.activeElement);
    if (e.key === 'ArrowDown') { list[Math.min(list.length - 1, at + 1)]?.focus(); e.preventDefault(); }
    else if (e.key === 'ArrowUp') {
      if (at <= 0) inputRef.current?.focus(); else list[at - 1]?.focus();
      e.preventDefault();
    } else if (e.key === 'Escape') { setOpen(false); inputRef.current?.focus(); e.stopPropagation(); }
  };

  function choose(n) {
    if (loadedIds.has(n.id)) onFocusNode(n.id); else onAddNode(n);
  }

  const typeNames = nodeTypes.map((nt) => nt.type);

  return (
    <div ref={rootRef} className="gx-search">
      <div className="gx-search-field">
        <GraphIcon name="search" size={15} />
        <input
          ref={inputRef}
          type="search"
          className="gx-control gx-search-input"
          role="combobox"
          aria-label={t('graph.searchPlaceholder')}
          aria-expanded={open}
          aria-controls={listId}
          aria-autocomplete="list"
          placeholder={t('graph.searchPlaceholder')}
          value={q}
          onChange={(e) => { setQ(e.target.value); setOpen(true); }}
          onFocus={() => setOpen(true)}
          onKeyDown={onInputKeyDown}
          autoComplete="off"
        />
      </div>
      {open && (
        <div className="gx-popover-panel gx-popover-start gx-popover-below gx-search-panel" id={listId}>
          <div className="gx-search-head">
            <select className="gx-control" aria-label={t('graph.nodeType')} value={type} onChange={(e) => setType(e.target.value)}>
              <option value="">{t('graph.allTypes')}</option>
              {typeNames.map((tp) => <option key={tp} value={tp}>{tp}</option>)}
            </select>
            <span className="gx-hint" aria-live="polite">{loading ? t('graph.loading') : t('graph.resultsCount', { count: total })}</span>
            {results.length > 0 && (
              <button type="button" className="gx-link-btn" onClick={() => onAddNodes(results)}>{t('graph.addAll')}</button>
            )}
          </div>
          {error && <div className="gx-error" role="alert">{error}</div>}
          <ul ref={listRef} className="gx-results" role="listbox" aria-label={t('graph.search')} onKeyDown={onListKeyDown}>
            {results.map((n) => {
              const loaded = loadedIds.has(n.id);
              return (
                <li key={n.id} role="presentation">
                  <button
                    type="button"
                    role="option"
                    aria-selected={false}
                    className={`gx-result${loaded ? ' gx-result-loaded' : ''}`}
                    onClick={() => choose(n)}
                    title={loaded ? t('graph.showOnCanvas') : t('graph.addToCanvas')}
                  >
                    <span className="gx-dot" style={{ background: typeColor(n.nodeType) }} />
                    <span className="gx-result-name">{n.name || n.canonicalName || n.id}</span>
                    <span className="gx-result-type">{n.nodeType}</span>
                    <span className="gx-result-add" aria-hidden="true">{loaded ? '◎' : '+'}</span>
                  </button>
                </li>
              );
            })}
          </ul>
          {!loading && results.length === 0 && !error && <div className="gx-hint gx-search-empty">{t('graph.noMatches')}</div>}
          {!end && (
            <button type="button" className="gx-link-btn gx-search-more" onClick={() => search(results.length)} disabled={loading}>{t('graph.loadMore')}</button>
          )}
        </div>
      )}
    </div>
  );
}

export default GraphSearchBox;
