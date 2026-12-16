import { useTranslation } from 'react-i18next';
import { useGraphKit } from './GraphKitContext';

const SIZES = [10, 25, 50, 100];

/** Server paging over an EnumerationResult (skip / maxResults / totalRecords / endOfResults). */
function GraphPager({ skip, pageSize, total, end, count, loading, onSkip, onPageSize, onRefresh }) {
  const { t } = useTranslation();
  const { btn } = useGraphKit();
  const small = `${btn.small} ${btn.secondary}`;
  const from = count === 0 ? 0 : skip + 1;
  const to = skip + count;
  return (
    <div className="gx-pager">
      <span className="gx-hint">{t('graph.pageRange', { from, to, total })}</span>
      <span className="gx-pager-controls">
        <label className="gx-inline-field">
          <span>{t('graph.pageSize')}</span>
          <select value={pageSize} onChange={(e) => onPageSize(Number(e.target.value))}>
            {SIZES.map((n) => <option key={n} value={n}>{n}</option>)}
          </select>
        </label>
        <button type="button" className={small} onClick={() => onSkip(Math.max(0, skip - pageSize))} disabled={loading || skip === 0}>{t('graph.previous')}</button>
        <button type="button" className={small} onClick={() => onSkip(skip + pageSize)} disabled={loading || end}>{t('graph.next')}</button>
        {onRefresh && <button type="button" className={small} onClick={onRefresh} disabled={loading}>{t('graph.refresh')}</button>}
      </span>
    </div>
  );
}

export default GraphPager;
