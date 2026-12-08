import { Navigate, useParams } from 'react-router';
import { useCs } from '../context';
import { usePage } from '../page';
import { GridForm } from './GridForm';
import { BreakdownForm, SliderForm, WasteForm } from './OtherForms';
import { useVopt } from './parts';

/** Data Entry: the approved log form for the chosen check sheet. */
export function EntryPage() {
  const { key } = useParams();
  const { sheets, boot } = useCs();
  const [vopt, setVopt, voCls] = useVopt();
  const t = sheets.find((x) => x.key === key);
  usePage({
    title: t ? `Log ${t.docCode}` : 'Data Entry',
    sub: <>Department: {boot.me.departmentName ?? '—'}{t ? <> · {t.categoryCode} · {t.name}</> : null}</>,
    bodyClass: `v-entry ${voCls}`,
  }, [t?.id, voCls, boot.me.departmentName]);

  if (!t) return sheets[0] ? <Navigate to={`/checksheets/entry/${sheets[0].key}`} replace /> : null;

  const props = { t, vopt, setVopt };
  return (
    <>
      {t.formKind === 'slider' ? <SliderForm key={t.id} {...props} />
        : t.formKind === 'breakdown' ? <BreakdownForm key={t.id} {...props} />
          : t.formKind === 'waste' ? <WasteForm key={t.id} {...props} />
            : <GridForm key={t.id} {...props} />}
    </>
  );
}
