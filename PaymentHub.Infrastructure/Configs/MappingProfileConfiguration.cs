using PaymentHub.Core.DTO.Request;
using PaymentHub.Core.DTO.Response;
using PaymentHub.Domain.Entities;
using AutoMapper;

namespace PaymentHub.Infrastructure.Configs
{
    public class MappingProfileConfiguration : Profile
    {
        public MappingProfileConfiguration()
        {
            CreateMap<User, AuthenticationResponse>(MemberList.None);
            CreateMap<User, UserResponse>(MemberList.None);
            CreateMap<BasicUser, BasicAuthResponse>(MemberList.None);
            CreateMap<AddUserRequest, User>(MemberList.None)
                .ForMember(dest => dest.DefaultRole, opt => opt.MapFrom(src => src.Role));
        }
    }
}
