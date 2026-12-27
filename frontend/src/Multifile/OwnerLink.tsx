import React from 'react';
import SeriesTitleLink from 'Series/SeriesTitleLink';
import useSeries from 'Series/useSeries';

interface OwnerLinkProps {
  seriesId: number;
  title: string;
}

function OwnerLink({ seriesId, title }: OwnerLinkProps) {
  const series = useSeries(seriesId);

  if (!series) {
    return <span>{title}</span>;
  }

  return <SeriesTitleLink titleSlug={series.titleSlug} title={title} />;
}

export default OwnerLink;
