import { Link } from 'react-router-dom';
import { MapPin } from 'lucide-react';
import clsx from 'clsx';
import { useQuery } from '@tanstack/react-query';

import { FadeInOnScroll } from '@/components/common';
import { getSupplyDictionary } from '@/api/supplyDictionaries';
import { Skeleton } from '@/components/ui';

export default function DestinationsGrid() {
  const { data: countries = [], isLoading } = useQuery({
    queryKey: ['supply', 'dictionaries', 'countries'],
    queryFn: () => getSupplyDictionary('countries'),
  });

  if (isLoading) {
    return (
      <section id="destinations" className="bg-sand py-16 md:py-24">
        <div className="mx-auto max-w-7xl px-4">
          <div className="mb-14 text-center">
            <Skeleton className="mx-auto h-10 w-64" />
            <div className="mx-auto mt-4 h-1 w-16 rounded-full bg-terracotta" />
          </div>
          <div className="grid grid-cols-1 gap-5 sm:grid-cols-2 lg:grid-cols-4">
            {[1, 2, 3, 4].map((i) => (
              <Skeleton key={i} className="aspect-[4/3] rounded-2xl" />
            ))}
          </div>
        </div>
      </section>
    );
  }

  if (countries.length === 0) return null;

  return (
    <section id="destinations" className="bg-sand py-16 md:py-24">
      <div className="mx-auto max-w-7xl px-4">
        <FadeInOnScroll>
          <div className="mb-14 text-center">
            <h2 className="font-heading text-3xl font-bold text-dark md:text-4xl">
              Популярные направления
            </h2>
            <div className="mx-auto mt-4 h-1 w-16 rounded-full bg-terracotta" />
          </div>
        </FadeInOnScroll>

        <div className="grid grid-cols-1 gap-5 sm:grid-cols-2 lg:grid-cols-4">
          {countries.map((country, idx) => {
            const isLarge = idx < 2;
            return (
              <FadeInOnScroll
                key={country.id}
                delay={idx * 0.08}
                className={clsx(isLarge && 'sm:col-span-2 lg:col-span-2')}
              >
                <Link
                  to={`/tours?countryId=${country.id}`}
                  className={clsx(
                    'group relative block overflow-hidden rounded-2xl',
                    isLarge ? 'aspect-[16/9]' : 'aspect-[4/3]',
                  )}
                >
                  <div className="h-full w-full bg-sand" aria-hidden="true" />
                  <div className="absolute inset-0 bg-gradient-to-t from-dark/80 via-dark/35 to-transparent" />
                  <div className="absolute inset-x-0 bottom-0 p-5">
                    <div className="flex items-center gap-1.5 text-white/70">
                      <MapPin size={14} />
                      <span className="text-sm">{country.name}</span>
                    </div>
                    <h3
                      className={clsx(
                        'mt-1 font-heading font-bold text-white',
                        isLarge ? 'text-2xl' : 'text-lg',
                      )}
                    >
                      {country.name}
                    </h3>
                  </div>
                </Link>
              </FadeInOnScroll>
            );
          })}
        </div>
      </div>
    </section>
  );
}
