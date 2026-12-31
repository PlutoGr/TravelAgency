import { Link } from 'react-router-dom';
import type { Booking } from '@/types';
import { bookingRemovedText, bookingTourTitle } from '@/api/bookings';
import { formatDate, formatMoney } from '@/utils/format';
import { availabilityLabel } from '@/utils/supplyLabels';
import { Card } from '@/components/ui';

export function BookingTitle({ booking }: { booking: Booking }) {
  const removed = bookingRemovedText(booking);
  return (
    <span>
      {bookingTourTitle(booking)}
      {removed ? <span className="mt-1 block text-sm font-medium text-amber-800">{removed}</span> : null}
    </span>
  );
}

export default function BookingSubjectBlock({
  booking,
  showStaff = false,
}: {
  booking: Booking;
  showStaff?: boolean;
}) {
  const offer = booking.offer;
  const hotelId = offer?.hotel.hotelId;
  const canLinkHotel = booking.subject?.kind === 'offer' && hotelId;
  const price = offer ? Number(offer.priceRub) : NaN;

  return (
    <Card className="space-y-3 p-5">
      <h3 className="font-heading text-base font-semibold text-dark">Предмет заявки</h3>
      <p className="font-medium text-dark">
        <BookingTitle booking={booking} />
      </p>
      {booking.subject?.startDate && (
        <p className="text-sm text-warm-gray">
          {formatDate(booking.subject.startDate)}
          {booking.subject.endDate ? ` — ${formatDate(booking.subject.endDate)}` : ''}
          {booking.subject.nights != null ? ` · ${booking.subject.nights} ноч.` : ''}
        </p>
      )}
      {offer && (
        <div className="space-y-2 text-sm text-dark">
          <p>
            {offer.hotel.country}
            {offer.hotel.resort ? `, ${offer.hotel.resort}` : ''}
          </p>
          <p>
            {offer.roomName} · {offer.mealName || offer.mealCode}
          </p>
          <p>
            Вылет из {offer.departureCity}: {formatDate(offer.departureDate)} — {formatDate(offer.returnDate)}
          </p>
          <p>
            {offer.adults} взр.
            {offer.childAges.length > 0 ? `, дети: ${offer.childAges.join(', ')}` : ''}
          </p>
          <p>{offer.flightIncluded ? 'Перелёт включён' : 'Без перелёта'}</p>
          {Number.isFinite(price) && <p className="font-heading text-lg font-bold text-primary">{formatMoney(price, 'RUB')}</p>}
          {!offer.priceConfirmed && <p className="text-amber-800">Цена не подтверждена</p>}
          <p>Отель: {availabilityLabel(offer.hotelAvailability)}</p>
          <p>Перелёт: {availabilityLabel(offer.flightAvailability)}</p>
          {offer.flights.length > 0 && (
            <ul className="space-y-1 text-warm-gray">
              {offer.flights.map((flight, index) => (
                <li key={`${flight.number}-${index}`}>
                  {flight.carrier} {flight.number}: {flight.fromAirport} → {flight.toAirport}
                </li>
              ))}
            </ul>
          )}
          {offer.surcharges.length > 0 && (
            <ul className="space-y-1">
              {offer.surcharges.map((item) => (
                <li key={item.name}>
                  {item.name}: {item.amountRub} ₽
                </li>
              ))}
            </ul>
          )}
          {canLinkHotel && (
            <Link to={`/tours/${hotelId}`} className="inline-flex text-sm font-medium text-primary">
              Страница отеля
            </Link>
          )}
        </div>
      )}
      {showStaff && booking.staff && (
        <div className="rounded-[12px] bg-sand p-3 text-sm text-dark">
          <p>Источник: {booking.staff.sourceName || booking.staff.sourceCode}</p>
          <p>Оператор: {booking.staff.operatorName || booking.staff.operatorCode}</p>
        </div>
      )}
    </Card>
  );
}
