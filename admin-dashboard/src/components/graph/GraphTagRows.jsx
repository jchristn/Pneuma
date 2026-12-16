import { useTranslation } from 'react-i18next';
import { useGraphKit } from './GraphKitContext';
import { isReservedTag, looksLikeId } from './graphUtils';

/**
 * Key/value editor for an entity's editable tags, with the reserved (Pneuma-managed) tags listed read-only
 * underneath (D6). `rows` is [{ key, value }].
 */
function GraphTagRows({ rows, onChange, reserved = [], idPrefix = 'gx-tag' }) {
  const { t } = useTranslation();
  const { CopyId } = useGraphKit();

  const update = (i, field, value) => onChange(rows.map((r, idx) => (idx === i ? { ...r, [field]: value } : r)));
  const remove = (i) => onChange(rows.filter((_, idx) => idx !== i));
  const add = () => onChange([...rows, { key: '', value: '' }]);

  return (
    <div className="gx-tags-editor">
      {rows.length === 0 && <div className="gx-hint">{t('graph.noTags')}</div>}
      {rows.map((r, i) => {
        const bad = r.key && isReservedTag(r.key);
        return (
          <div className="gx-tag-row" key={i}>
            <input
              id={`${idPrefix}-key-${i}`}
              aria-label={t('graph.tagKey')}
              placeholder={t('graph.tagKey')}
              value={r.key}
              className={bad ? 'gx-input-invalid' : ''}
              onChange={(e) => update(i, 'key', e.target.value)}
            />
            <input
              id={`${idPrefix}-value-${i}`}
              aria-label={t('graph.tagValue')}
              placeholder={t('graph.tagValue')}
              value={r.value}
              onChange={(e) => update(i, 'value', e.target.value)}
            />
            <button type="button" className="gx-icon-btn" onClick={() => remove(i)} title={t('graph.removeTag')} aria-label={t('graph.removeTag')}>×</button>
            {bad && <div className="gx-field-error">{t('graph.reservedTagError', { key: r.key })}</div>}
          </div>
        );
      })}
      <button type="button" className="gx-link-btn" onClick={add}>{t('graph.addTag')}</button>
      {reserved.length > 0 && (
        <div className="gx-reserved">
          <div className="gx-subtle-heading" title={t('graph.reservedTagsTip')}>{t('graph.reservedTags')}</div>
          <dl className="gx-kv">
            {reserved.map((r) => (
              <div key={r.key} className="gx-kv-row">
                <dt>{r.key}</dt>
                <dd>{looksLikeId(r.value) ? <CopyId value={r.value} /> : r.value}</dd>
              </div>
            ))}
          </dl>
        </div>
      )}
    </div>
  );
}

export default GraphTagRows;
