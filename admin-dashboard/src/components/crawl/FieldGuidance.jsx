// A setting's longer guidance, from the settings schema. Text between backticks is code and keeps its line breaks.
function FieldGuidance({ id, guidance }) {
  return (
    <div id={id} className="field-guidance" role="note">
      {guidance.map((g) => (
        <div key={g.title}>
          <strong>{g.title}</strong>
          <ul>
            {(g.lines || []).map((line) => (
              <li key={line}>{line.split('`').map((part, i) => (i % 2 ? <code key={i} className={part.includes('\n') ? 'code-block' : undefined}>{part}</code> : part))}</li>
            ))}
          </ul>
        </div>
      ))}
    </div>
  );
}

export default FieldGuidance;
