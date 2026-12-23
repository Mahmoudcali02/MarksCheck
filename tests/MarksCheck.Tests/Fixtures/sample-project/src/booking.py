def create_booking(room, date):
    if not date:
        raise ValueError('date required')
    return {'room': room, 'date': date}
