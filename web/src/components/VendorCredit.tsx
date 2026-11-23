import { useTranslation } from 'react-i18next';
import { useSession } from '../auth/Session';

/** "[vendor logo] Product": the vendor's mark followed by the word in the logo's own ink. */
export function VendorCredit({ className = '' }: { className?: string }) {
  const { t } = useTranslation();
  const { branding } = useSession();
  const vendor = branding?.vendor;
  return (
    <span className={`vendor-credit ${className}`}>
      {vendor?.logoUrl ? <img src={vendor.logoUrl} alt={vendor.fullName} className="vendor-logo" /> : <b>{vendor?.fullName}</b>}
      <b>{t('app.creditAfter')}</b>
    </span>
  );
}
